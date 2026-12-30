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
/// Street tiles that go must be removed first: otherwise they hold their ground.
/// </summary>
/// <param name="standing">The Bridge tool bridges, or null if none stays up. They take over the ground they were built on.</param>
/// <param name="kept">The level ground of prefabs that stay, or null if the take-down doesn't hold it.</param>
/// <param name="after">The bridge that is taken down, if it is one of <paramref name="standing"/>: only the newer ones are on its ground.</param>
/// <param name="paintOnly">For records without heights, after a heightmap import: a standing ramp takes over road paint only.</param>
/// <param name="region">The Keep areas with what stands in them, or null. <paramref name="groups"/> must spare them too.</param>
/// <param name="over">The roads, POIs and towns that can stand on this ground, in a project with Keep areas.</param>
/// <param name="tunnels">The tunnels that stay. They take over the ground under their approaches.</param>
internal sealed class GroundTakeDown(World world, PrefabLibrary library, EditSession session, PlacedGroupSites groups,
    List<PlacedBridge>? standing, KeptGround? kept, PlacedBridge? after = null, bool paintOnly = false,
    KeptRegion? region = null, StandingGround? over = null, List<PlacedTunnel>? tunnels = null)
{
    private readonly StreetTileLevels _tiles = new(world, library);
    private readonly StandingBridges _bridges = new(world, library, standing, session, after, paintOnly);
    private readonly StandingTunnels _tunnels = new(world, paintOnly ? null : tunnels, session);

    /// <summary>Puts back the records of one item, given in the order they were made.</summary>
    internal void Restore(params IReadOnlyList<byte[]> records)
    {
        var keep = _bridges.HandOn(records);
        var approaches = _tunnels.HandOn(records);
        for (int i = records.Count - 1; i >= 0; i--)
            GroundRecord.Restore(world, records[i], session, keep, groups.Contains, _tiles, kept, approaches.Count == 0 ? null : approaches);
    }

    /// <summary>What a take-down does with a road, or with a POI and its road.</summary>
    internal enum Cut
    {
        /// <summary>It has no ground in the Keep areas, so all of it comes back.</summary>
        Goes,
        /// <summary>It crosses the edge.</summary>
        AtEdge,
        /// <summary>All its ground is in the Keep areas: it was cut before, or never reached out. It stays as it is.</summary>
        Stays,
    }

    /// <summary>
    /// What happens to <paramref name="pieces"/>. A POI and its road are one thing: the road fits the level ground of the POI, so if
    /// one of them has a tail, the other one has too.
    /// </summary>
    internal Cut CutOf(params IReadOnlyList<IOrderedGround> pieces)
    {
        if (region is null) return Cut.Goes;
        var records = pieces.Select(p => p.Ground).Where(g => g.Length > 0).ToList();
        if (records.Count > 0 && records.All(g => GroundRecord.LiesIn(g, region))) return Cut.Stays;
        return records.Concat(pieces.Select(p => p.Tail).OfType<byte[]>()).Any(g => GroundRecord.ReachesInto(g, region)) ? Cut.AtEdge : Cut.Goes;
    }

    /// <summary>
    /// Puts back the ground of a road or POI outside the Keep areas (all of it without them), as <see cref="CutOf"/> says. What it
    /// changed inside stays in its record, to come back when it is taken down without the Keep area, and a tail fades out from
    /// the edge.
    /// </summary>
    internal void TakeOut(IOrderedGround piece, Cut cut)
    {
        if (cut == Cut.Stays)
        {
            over?.Settle(piece);
            return;
        }
        var bounds = GroundRecord.BoundsOf(piece.Ground).Union(GroundRecord.BoundsOf(piece.Tail ?? []));
        if (piece.Tail is null && cut == Cut.Goes && over?.IsUnder(piece, bounds) != true)
        {
            Restore(piece.Ground);
            if (region is not null) piece.Ground = [];
            over?.Settle(piece);
            return;
        }
        var (inside, tail, change) = GroundRecord.Cut(world, piece.Ground, piece.Tail, region, tails: cut == Cut.AtEdge);
        Restore(piece, change);
        piece.Ground = inside.Count == 0 ? [] : GroundRecord.WriteRuns(inside);
        piece.Tail = tail.Count == 0 ? null : GroundRecord.WriteRuns(tail);
        over?.Settle(piece);
    }

    /// <summary>Puts back the ground of an organic town. The tails of roads that were built on it go up or down with it.</summary>
    internal void TakeOut(Outskirts.TownOutskirts town)
    {
        if (town.Tail is null && over?.IsUnder(town, GroundRecord.BoundsOf(town.Ground)) != true)
        {
            Restore(town.Ground);
            over?.Settle(town);
            return;
        }
        var change = GroundRecord.Cut(world, town.Ground, town.Tail, null, tails: false).Change;
        Restore(town, change);
        // Off the ground now, so what goes after this town, and the slopes beside what stays, no longer change it.
        town.Tail = null;
        over?.Settle(town);
    }

    private void Restore(IOrderedGround item, List<GroundRecord.GroundRun> change)
    {
        var held = new List<StandingGround.HeldCell>();
        var sloped = new List<(int X, int Z)>();
        Restore(GroundRecord.WriteRuns(over?.Shift(item, change, held, sloped) ?? change));
        // A newer town or POI stands on these at a height of its own, so there is nothing to put back. The slope beside it still needs
        // to know what the item had done there.
        foreach (var (x, z, before, after) in held) kept?.Add(x, z, world.Height[x, z], before, after, stays: true);
        foreach (var (x, z) in sloped) kept?.AddSlope(x, z);
    }

    /// <summary>Gives the prefabs that stay their level ground again, after the last record.</summary>
    internal void Level()
    {
        if (kept is null) return;
        kept.Level(session);
        over?.Follow(kept.Moved, kept.Staying, library);
    }
}
