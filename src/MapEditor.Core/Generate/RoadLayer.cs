using System.Numerics;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Generate;

/// <summary>Draws one stage run's roads, eases their steps and records the ground each one replaced.</summary>
internal sealed class RoadLayer(World world, PrefabLibrary library, EditSession session, GroundCaptures captures,
    BuildCounter orders, IReadOnlyList<GridRect>? keepGround = null)
{
    private readonly RoadOp.PrefabFootprintIndex _prefabIndex = new(world, library);
    private readonly Func<int, bool> _locked = RoadSteps.UnderPrefab(world, library);
    private readonly Func<int, bool> _nearExit = RoadSteps.NearStreetExit(world, library);
    private readonly PrefabPlacer.StreetTileIndex _streetTiles = new(world, library, keepGround);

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
        captures.Add(world, path, line, () =>
        {
            RoadOp.Draw(world, path, line, profile, session, library, cellEdits, _prefabIndex, onSamePaint, keepGround);
            // A sharp turn on a slope, or this road over an earlier one, can leave a step across the road (#312).
            RoadSteps.Ease(world, line, path.Radius, library, session, _locked, _nearExit, _streetTiles);
        }, bytes => road.Ground = bytes, samePaint);
    }
}
