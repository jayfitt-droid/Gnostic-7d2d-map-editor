using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Generate;

/// <summary>
/// The drawn features that stay in one stage edit because the approach of a tunnel is on their ground (#1087). Without the feature, the
/// ground from before it would block the opening. A long river stays whole. Over the middle of a tunnel the ground only rises, so that
/// holds nothing.
/// </summary>
internal sealed class TunnelHold
{
    private readonly HashSet<object> _features;
    private readonly HashSet<(int Cx, int Cz)> _cells;
    private readonly HashSet<object> _stayed = [];

    private TunnelHold(List<Feature> features)
    {
        _features = new(features, ReferenceEqualityComparer.Instance);
        _cells = [.. features.SelectMany(f => f.Cells).Select(c => (c[0], c[1]))];
    }

    /// <summary>Null when no feature stays.</summary>
    /// <param name="tunnels">The tunnels that stand after the edit.</param>
    internal static TunnelHold? Find(World world, List<Feature> features, StampLibrary stamps, IReadOnlyList<PlacedTunnel> tunnels)
    {
        if (tunnels.Count == 0) return null;
        List<IReadOnlyList<GridRect>> approaches = [.. tunnels.Select(ApproachesOf)];
        var held = features.Where(f => f.Drawn).GroupBy(KeyOf)
            .Where(chain => chain.Any(f => Meets(world.Size, f, stamps, approaches))).SelectMany(chain => chain).ToList();
        return held.Count == 0 ? null : new(held);
    }

    /// <summary>The ground that the approaches changed, and the road with its verges out of each opening.</summary>
    private static List<GridRect> ApproachesOf(PlacedTunnel tunnel) =>
        [.. tunnel.Grounds.Take(2).SelectMany(GroundRecord.ChangedCells), .. TunnelCutting.RoadsOut(tunnel)];

    /// <summary>Whether the ground of a feature, cell by cell, meets one of the <paramref name="areas"/> of the tunnels.</summary>
    /// <param name="anyWater">For a feature that isn't drawn yet: also the cells that can get water.</param>
    internal static bool Meets(int worldSize, Feature feature, StampLibrary stamps, IEnumerable<IReadOnlyList<GridRect>> areas, bool anyWater = false)
    {
        var reach = feature.Reach(worldSize);
        var rows = areas.Where(a => GroupGroundEdit.Overlaps(TunnelBuffer.BoundsOf(a), reach)).SelectMany(a => a)
            .Where(r => GroupGroundEdit.Overlaps(r, reach))
            .SelectMany(r => Enumerable.Range(r.Z0, r.Z1 - r.Z0).Select(z => (Z: z, r.X0, r.X1))).ToLookup(r => r.Z);
        return rows.Count > 0 && FeatureStage.AreaOf(worldSize, feature, stamps, anyWater)
            .Any(run => Enumerable.Range(run.Z0, run.Z1 - run.Z0).Any(z => rows[z].Any(r => r.X0 < run.X1 && run.X0 < r.X1)));
    }

    /// <summary>What counts as one feature: a long river with its end lake is one.</summary>
    internal static object KeyOf(Feature feature) => feature.Chain == 0 ? feature : feature.Chain;

    internal bool Holds(object item) => _features.Contains(item);

    /// <summary>Whether one of these features has the 150 m cell.</summary>
    internal bool IsOn(int cx, int cz) => _cells.Contains((cx, cz));

    /// <summary>Whether one of these features has a cell of a POI group's site.</summary>
    internal bool IsOn(IEnumerable<GridRect> site) => TownCells.Touched(site).Overlaps(_cells);

    /// <summary>These cells with the ones of the features unusable for towns.</summary>
    internal TownCells KeepClear(TownCells cells) =>
        cells.KeepClear([(_cells.Select(c => new GridRect(c.Cx, c.Cz, c.Cx + 1, c.Cz + 1).Scale(TownSiteStage.Cell)), 0)]);

    /// <summary>Notes a feature that the edit would have taken out, for <see cref="Stayed"/>.</summary>
    internal void Stay(Feature feature) => _stayed.Add(KeyOf(feature));

    /// <summary>How many features the edit would have taken out.</summary>
    internal int Stayed => _stayed.Count;
}
