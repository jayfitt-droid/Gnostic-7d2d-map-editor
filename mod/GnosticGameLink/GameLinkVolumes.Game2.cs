#if GAME2
using static MapEditor.Core.GameLink.GameLinkRebuildArea;

namespace GnosticGameLink;

internal static partial class GameLinkVolumes
{
    // Game 2.6 stores volume IDs as list indexes in saved chunks. Keep the retired slots serializable and inert
    // so saved chunks elsewhere still point to the same IDs. Never leave a retired volume at its old bounds.
    private static readonly Vector3i RetiredVolumePosition = new(0, -1024, 0);

    public static HashSet<SleeperVolume> Remove(World world, ISet<(int X, int Z)> chunks)
    {
        var removed = new HashSet<SleeperVolume>();
        try
        {
            if (world.ChunkCache.ChunkProvider.GetDynamicPrefabDecorator() is not { } decorator)
            {
                Log.Warning("[Gnostic Game Link] The rebuild removed no sleeper, trigger or wall volumes: the game has no list of POIs.");
                return removed;
            }
            var prefabs = decorator.GetDynamicPrefabs();
            int sleepers = Retire(world.sleeperVolumes, world.sleeperVolumeMap,
                volume => (volume.BoxMin, volume.BoxMax), volume =>
                {
                    volume.DespawnAndReset(world);
                    volume.PrefabInstance?.sleeperVolumes.Remove(volume);
                    removed.Add(volume);
                    var empty = new SleeperVolume { isQuestExclude = true };
                    empty.SetMinMax(RetiredVolumePosition, RetiredVolumePosition);
                    return empty;
                }, chunks, (min, max) => HasOwner(prefabs, min, max, (prefab, start, size) =>
                    prefab.SleeperVolumes.Any(volume => volume.used && volume.startPos == start && volume.size == size)));
            int triggers = Retire(world.triggerVolumes, world.triggerVolumeMap,
                volume => (volume.BoxMin, volume.BoxMax), volume =>
                {
                    volume.PrefabInstance?.triggerVolumes.Remove(volume);
                    var empty = new TriggerVolume();
                    empty.SetMinMax(RetiredVolumePosition, RetiredVolumePosition);
                    return empty;
                }, chunks, (min, max) => HasOwner(prefabs, min, max, (prefab, start, size) =>
                    prefab.TriggerVolumes.Any(volume => volume.startPos == start && volume.size == size)));
            int walls = Retire(world.wallVolumes, world.wallVolumeMap,
                volume => (volume.BoxMin, volume.BoxMax), volume =>
                {
                    volume.PrefabInstance?.wallVolumes.Remove(volume);
                    var empty = new WallVolume();
                    empty.SetMinMax(RetiredVolumePosition, RetiredVolumePosition);
                    return empty;
                }, chunks, (min, max) => HasOwner(prefabs, min, max, (prefab, start, size) =>
                    prefab.WallVolumes.Any(volume => volume.startPos == start && volume.size == size)), isWall: true);
            Log.Out($"[Gnostic Game Link] The rebuild removed {sleepers} sleeper volumes, {triggers} trigger volumes and {walls} wall volumes.");
        }
        catch (Exception ex)
        {
            Log.Warning($"[Gnostic Game Link] The rebuild could not remove the volumes in the rebuilt chunks: {ex.Message}");
        }
        return removed;
    }

    private static int Retire<T>(List<T> volumes, Dictionary<Vector3i, List<int>> index,
        Func<T, (Vector3i Min, Vector3i Max)> bounds, Func<T, T> retire,
        ISet<(int X, int Z)> chunks, Func<Vector3i, Vector3i, bool> hasOwner, bool isWall = false)
    {
        int count = 0;
        lock (volumes)
        {
            for (int id = 0; id < volumes.Count; id++)
            {
                var volume = volumes[id];
                var (min, max) = bounds(volume);
                if (min == RetiredVolumePosition ||
                    !RemovesVolume(new Footprint(min.x, min.z, max.x, max.z), chunks, isWall, () => hasOwner(min, max)))
                    continue;

                volumes[id] = retire(volume);
                if (index.TryGetValue(min, out var ids))
                {
                    ids.Remove(id);
                    if (ids.Count == 0) index.Remove(min);
                }
                count++;
            }
        }
        return count;
    }

    private static bool HasOwner(List<PrefabInstance> prefabs, Vector3i min, Vector3i max,
        Func<Prefab, Vector3i, Vector3i, bool> hasVolume)
    {
        var size = max - min;
        foreach (var instance in prefabs)
        {
            var start = instance.boundingBoxPosition;
            var end = start + instance.boundingBoxSize;
            bool overlaps = start.x <= max.x && end.x > min.x &&
                start.y <= max.y && end.y > min.y && start.z <= max.z && end.z > min.z;
            // The decorator loads an already rotated prefab, including its volume starts and sizes.
            if (overlaps && instance.prefab is { } prefab && hasVolume(prefab, min - start, size)) return true;
        }
        return false;
    }
}
#endif
