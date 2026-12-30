using System.Numerics;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Generate;

/// <summary>
/// Draws one stage run's roads, eases their steps and records the ground each one replaced. Nothing is drawn in
/// <paramref name="keepGround"/> and <paramref name="kept"/>, the Keep areas, and the banks come out of the ground before them.
/// </summary>
internal sealed class RoadLayer(World world, PrefabLibrary library, EditSession session, GroundCaptures captures,
    BuildCounter orders, IReadOnlyList<GridRect>? keepGround = null, KeptRegion? kept = null)
{
    private readonly RoadOp.PrefabFootprintIndex _prefabIndex = new(world, library);
    private readonly Func<int, bool> _locked = Locked(world, RoadSteps.UnderPrefab(world, library), kept);
    /// <summary>The blocks of the Keep areas that <see cref="_streetTiles"/> has.</summary>
    private readonly HashSet<int> _keptBlocks = [];
    private readonly Func<int, bool> _nearExit = RoadSteps.NearStreetExit(world, library);
    private readonly PrefabPlacer.StreetTileIndex _streetTiles = new(world, library, keepGround);

    /// <summary>The ground of the tunnels in the Keep areas.</summary>
    private readonly IReadOnlyList<GridRect> _tunnels = kept?.TunnelGround ?? [];

    private readonly bool _hasGroups = world.Prefabs.Any(p => p.Group is not null);

    internal void Lay(HighwayRoad road, RoadPath path, List<Vector2> line, float[] profile,
        Func<int, (bool Paint, bool Grade)>? cellEdits = null)
    {
        if (_hasGroups) road.GroundOrder = GroupGroundEdit.NextOrder(world);
        road.BuildOrder = orders.Next();
        // With an order, a road can stay when an older one under it goes, so it records its paint there too. Several threads draw it.
        List<GroundRecord.GroundRun>? samePaint = road.BuildOrder == 0 ? null : [];
        Action<int, int, RoadType>? onSamePaint = samePaint is null ? null : (x, z, type) =>
        {
            lock (samePaint) samePaint.Add(new(5, z, x, 1, [(int)type, (int)type]));
        };
        var spared = keepGround;
        if (kept is not null)
        {
            // Easing a step reaches a little further than a bank.
            float reach = path.MaxReach + 4 * RoadSteps.MaxEase;
            foreach (var rect in kept.RectanglesNear(line, reach, _keptBlocks)) _streetTiles.Add(null, rect);
            spared = [.. keepGround ?? [], .. kept.RectanglesNear(line, reach)];
        }
        var behind = BehindTunnelEnds(line);
        if (behind is not null)
        {
            var edits = cellEdits;
            cellEdits = i => behind(i) ? (false, false) : edits?.Invoke(i) ?? (true, true);
        }
        captures.Add(world, path, line, () =>
        {
            RoadOp.Draw(world, path, line, profile, session, library, cellEdits, _prefabIndex, onSamePaint, spared);
            // A sharp turn on a slope, or this road over an earlier one, can leave a step across the road (#312).
            RoadSteps.Ease(world, line, path.Radius, library, session, _locked, _nearExit, _streetTiles);
        }, bytes => road.Ground = bytes, samePaint);
    }

    /// <summary>
    /// A road that goes on from a tunnel in a Keep area starts on open ground, but with a mountain behind it. Its bank would cut a hollow
    /// in that, beside the opening. Gives the cells behind such an end, or null if the road has none. Cells nearer to a part of the road
    /// that comes back there aren't among them.
    /// </summary>
    private Func<int, bool>? BehindTunnelEnds(List<Vector2> line)
    {
        if (_tunnels.Count == 0) return null;
        var ends = new[] { (End: line[0], Next: line[1]), (End: line[^1], Next: line[^2]) }.Select(e => (e.End, Back: Vector2.Normalize(e.End - e.Next)))
            .Where(e => e.End + e.Back * 2 is var p && _tunnels.Any(r => r.Contains((int)p.X, (int)p.Y))).ToList();
        if (ends.Count == 0) return null;
        const float reach = 60;
        bool Behind(Vector2 p, Vector2 end, Vector2 back, float beyond = 0) => Vector2.Dot(p - end, back) > beyond;
        // The road can come back to there if its route was changed.
        var returns = ends.ConvertAll(e => TunnelBuffer.Metres(line).Where(p => Behind(p, e.End, e.Back, 1) && Vector2.Distance(p, e.End) < 2 * reach).ToList());
        return i =>
        {
            var p = new Vector2(i % world.Size + 0.5f, i / world.Size + 0.5f);
            for (int n = 0; n < ends.Count; n++)
            {
                var (end, back) = ends[n];
                float distance = Vector2.Distance(p, end);
                if (distance < reach && Behind(p, end, back) && !returns[n].Exists(r => Vector2.Distance(p, r) < distance)) return true;
            }
            return false;
        };
    }

    private static Func<int, bool> Locked(World world, Func<int, bool> underPrefab, KeptRegion? kept) =>
        kept is null ? underPrefab : i => kept.Contains(i % world.Size, i / world.Size) || underPrefab(i);
}
