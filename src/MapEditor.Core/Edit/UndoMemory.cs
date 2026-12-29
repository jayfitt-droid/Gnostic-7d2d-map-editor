using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Outskirts;

namespace MapEditor.Core.Edit;

/// <summary>
/// The estimated memory of undo data. Ground records, saved layers and the record lists of features are shared between steps:
/// they are replaced and never edited in place, so the history counts each one once, by reference.
/// </summary>
internal static class UndoMemory
{
    // Include the array and its reference in the list.
    private const long PairBytes = 40;
    private const long RunBytes = 48;
    private const long PlacedPrefabBytes = 48;
    private const long TunnelPointBytes = 12;

    /// <summary>An item's own bytes. Its shared data is added to <paramref name="shared"/> and not counted here.</summary>
    internal static long ItemBytes(object? item, HashSet<object>? shared)
    {
        switch (item)
        {
            case Feature feature:
                AddShared(shared, feature.Cells);
                AddShared(shared, feature.Water);
                AddShared(shared, feature.Clipped);
                AddShared(shared, feature.SparedGround);
                AddShared(shared, feature.Held);
                return 144;
            case HighwayRoad road:
                AddShared(shared, road.Ground);
                AddShared(shared, road.Tail);
                return 128 + PairBytes * road.Points.Count + PlacedPrefabBytes * road.Prefabs.Count;
            case WildernessPoi poi:
                AddShared(shared, poi.Ground);
                AddShared(shared, poi.Tail);
                return 128 + PlacedPrefabBytes * poi.Prefabs.Count
                    + (poi.Road is null ? 0 : ItemBytes(poi.Road, shared));
            case PlacedBridge bridge:
                if (shared is not null)
                    foreach (var ground in bridge.Grounds) AddShared(shared, ground);
                return 144 + 8L * bridge.Grounds.Count + PlacedPrefabBytes * bridge.Prefabs.Count;
            case PlacedTunnel tunnel:
                if (shared is not null)
                    foreach (var ground in tunnel.Grounds) AddShared(shared, ground);
                return 192 + TunnelPointBytes * tunnel.Line.Count + 8L * tunnel.Grounds.Count + PlacedPrefabBytes * tunnel.Prefabs.Count;
            case PrefabInstance prefab:
                AddShared(shared, prefab.Group?.GroundRecord);
                return 128 + 16L * prefab.ExtraAttributes.Count;
            case TownSite town:
                AddShared(shared, town.Outskirts?.Ground);
                AddShared(shared, town.Outskirts?.Tail);
                return 104 + PairBytes * (town.Cells.Count + (long)town.Reserve.Count + (town.Land?.Count ?? 0))
                    + PlacedPrefabBytes * (town.Outskirts?.Prefabs.Count ?? 0);
            case TownOutskirts outskirts:
                AddShared(shared, outskirts.Ground);
                AddShared(shared, outskirts.Tail);
                return 128 + PairBytes * (outskirts.Gates.Count + (long)outskirts.Tiles.Count) + PlacedPrefabBytes * outskirts.Prefabs.Count;
            default:
                return 64;
        }
    }

    internal static void AddShared(HashSet<object>? shared, byte[]? data)
    {
        if (data is { Length: > 0 }) shared?.Add(data);
    }

    private static void AddShared(HashSet<object>? shared, IReadOnlyList<int[]>? records)
    {
        if (records is { Count: > 0 }) shared?.Add(records);
    }

    /// <summary>The bytes of one piece of shared data.</summary>
    internal static long SharedBytes(object data) => data switch
    {
        byte[] bytes => bytes.LongLength,
        IReadOnlyList<int[]> records => (records[0] is { Length: <= 2 } ? PairBytes : RunBytes) * records.Count,
        _ => throw new ArgumentException($"{data.GetType()} is not shared undo data.", nameof(data)),
    };
}
