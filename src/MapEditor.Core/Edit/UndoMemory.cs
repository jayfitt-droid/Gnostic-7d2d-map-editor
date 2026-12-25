using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Outskirts;

namespace MapEditor.Core.Edit;

internal static class UndoMemory
{
    // Include the array and its reference in the list.
    private const long PairBytes = 40;
    private const long RunBytes = 48;
    private const long PlacedPrefabBytes = 48;

    internal static long ItemBytes(object? item, HashSet<byte[]>? shared)
    {
        switch (item)
        {
            case Feature feature:
                return 144 + PairBytes * feature.Cells.Count
                    + RunBytes * (feature.Water.Count + (long)feature.Clipped.Count + (feature.SparedGround?.Count ?? 0));
            case HighwayRoad road:
                AddShared(shared, road.Ground);
                return 128 + PairBytes * road.Points.Count + PlacedPrefabBytes * road.Prefabs.Count;
            case WildernessPoi poi:
                AddShared(shared, poi.Ground);
                return 128 + PlacedPrefabBytes * poi.Prefabs.Count
                    + (poi.Road is null ? 0 : ItemBytes(poi.Road, shared));
            case PlacedBridge bridge:
                if (shared is not null)
                    foreach (var ground in bridge.Grounds) AddShared(shared, ground);
                return 144 + 8L * bridge.Grounds.Count + PlacedPrefabBytes * bridge.Prefabs.Count;
            case PrefabInstance prefab:
                AddShared(shared, prefab.Group?.GroundRecord);
                return 128 + 16L * prefab.ExtraAttributes.Count;
            case TownSite town:
                AddShared(shared, town.Outskirts?.Ground);
                return 104 + PairBytes * (town.Cells.Count + (long)town.Reserve.Count + (town.Land?.Count ?? 0))
                    + PlacedPrefabBytes * (town.Outskirts?.Prefabs.Count ?? 0);
            case TownOutskirts outskirts:
                AddShared(shared, outskirts.Ground);
                return 128 + PairBytes * (outskirts.Gates.Count + (long)outskirts.Tiles.Count) + PlacedPrefabBytes * outskirts.Prefabs.Count;
            default:
                return 64;
        }
    }

    internal static void AddShared(HashSet<byte[]>? shared, byte[]? data)
    {
        if (data is { Length: > 0 }) shared?.Add(data);
    }
}
