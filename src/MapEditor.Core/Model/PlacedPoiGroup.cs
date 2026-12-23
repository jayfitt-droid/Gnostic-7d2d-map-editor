using MapEditor.Core.Ops;

namespace MapEditor.Core.Model;

/// <summary>One placed group. Members and snapshots share this record until the group is edited.</summary>
public sealed record PlacedPoiGroup(Guid Id, string Name, int Ground, byte[] GroundRecord,
    IReadOnlyDictionary<string, StoredPrefabInfo>? Facts = null, int Blend = PrefabPlacer.StreetTileBlend, long Order = 0);
