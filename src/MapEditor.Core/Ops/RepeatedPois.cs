using System.Numerics;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <summary>A POI that stands in a town more than once, and all its copies there.</summary>
public sealed record RepeatedPoi(PrefabInfo Poi, IReadOnlyList<PrefabInstance> Copies);

/// <summary>Which POIs a town has more than once. Its street tiles, parts, traders and pieces of bridges and tunnels don't count.</summary>
public static class RepeatedPois
{
    /// <summary>The repeated POIs among a town's prefabs, in the order in which they first come. A prefab that isn't in the library is left out.</summary>
    public static List<RepeatedPoi> In(IEnumerable<PrefabInstance> town, PrefabLibrary library) =>
        [.. town.Select(p => (Prefab: p, Info: library.Find(p.Name))).Where(p => p.Info is { } info && Counts(info))
            .GroupBy(p => p.Info!.Name).Where(g => g.Count() > 1).Select(g => new RepeatedPoi(g.First().Info!, [.. g.Select(p => p.Prefab)]))];

    /// <summary>How many POIs of a town repeat: the copies of each beyond the first.</summary>
    public static int Count(IEnumerable<PrefabInstance> town, PrefabLibrary library) => In(town, library).Sum(r => r.Copies.Count - 1);

    // A bridge or tunnel is made of many copies of the same few pieces.
    internal static bool Counts(PrefabInfo info) => info is { IsStreetTile: false, IsPart: false, IsTrader: false, IsBridgeSection: false }
        && !TunnelPrefabs.IsPiece(info.Name);
}

/// <summary>Where each POI of a town that is being planned stands. The same POI in another town isn't one of its copies.</summary>
internal sealed class TownCopies
{
    private readonly Dictionary<string, List<Vector2>> _centres = new(StringComparer.OrdinalIgnoreCase);

    public void Add(PrefabInfo info, Vector2 centre)
    {
        if (!RepeatedPois.Counts(info)) return;
        if (!_centres.TryGetValue(info.Name, out var list)) _centres[info.Name] = list = [];
        list.Add(centre);
    }

    public bool Has(PrefabInfo info) => _centres.ContainsKey(info.Name);

    /// <summary>How far the nearest copy in the town of a POI the town has is from a place.</summary>
    public float Nearest(PrefabInfo info, Vector2 at) => _centres[info.Name].Min(c => Vector2.Distance(c, at));
}
