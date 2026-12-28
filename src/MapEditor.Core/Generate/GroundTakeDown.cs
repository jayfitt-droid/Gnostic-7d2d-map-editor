using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Generate;

/// <summary>
/// The one way to put back the ground under what is taken down. It holds everything that must be spared, so no take-down can
/// forget one of them: placed groups, street tiles, the Bridge tool bridges that stay up, the prefabs that stay, and the Keep
/// areas with what stands in them. Make it before the first record is restored, call <see cref="Restore"/> for each item, the
/// newest first, then <see cref="Level"/> once.
/// Street tiles that go must be removed first, or be in <paramref name="leaving"/>: otherwise they hold their ground.
/// </summary>
/// <param name="standing">The Bridge tool bridges, or null if none stays up. They take over the ground they were built on.</param>
/// <param name="kept">The level ground of prefabs that stay, or null if the take-down doesn't hold it.</param>
/// <param name="after">The bridge that is taken down, if it is one of <paramref name="standing"/>: only the newer ones are on its ground.</param>
/// <param name="leaving">Prefabs that go in the same edit, whose street tiles hold no ground.</param>
/// <param name="paintOnly">For records without heights, after a heightmap import: a standing ramp takes over road paint only.</param>
/// <param name="region">The Keep areas with what stands in them, or null. <paramref name="groups"/> must spare them too.</param>
internal sealed class GroundTakeDown(World world, PrefabLibrary library, EditSession session, PlacedGroupSites groups,
    List<PlacedBridge>? standing, KeptGround? kept, PlacedBridge? after = null, IReadOnlySet<PrefabInstance>? leaving = null, bool paintOnly = false,
    KeptRegion? region = null)
{
    private readonly StreetTileLevels _tiles = new(world, library, leaving);
    private readonly StandingBridges _bridges = new(world, library, standing, session, after, paintOnly);

    /// <summary>Puts back the records of one item, given in the order they were made.</summary>
    internal void Restore(params IReadOnlyList<byte[]> records)
    {
        var keep = _bridges.HandOn(records);
        for (int i = records.Count - 1; i >= 0; i--)
            GroundRecord.Restore(world, records[i], session, keep, groups.Contains, _tiles, kept);
    }

    /// <summary>
    /// Puts back the part of a record outside the Keep areas and gives the part inside, for the item to keep: that ground comes
    /// back when the item is taken down without the Keep area. Empty when the record has nothing inside.
    /// </summary>
    internal byte[] RestoreOutside(byte[] record)
    {
        if (region is null)
        {
            Restore(record);
            return [];
        }
        var (inside, outside) = GroundRecord.Split(record, region);
        if (outside.Length == 0) return inside;
        // Not the whole record: a standing bridge would take over the ground inside from the item that keeps it.
        Restore(outside);
        return inside;
    }

    /// <summary>Gives the prefabs that stay their level ground again, after the last record.</summary>
    internal void Level() => kept?.Level(session);
}
