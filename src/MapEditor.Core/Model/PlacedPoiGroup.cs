using System.Text.Json.Serialization;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Model;

/// <summary>One placed group. Members and snapshots share this record until the group is edited.</summary>
public sealed record PlacedPoiGroup(Guid Id, string Name, int Ground, byte[] GroundRecord,
    IReadOnlyDictionary<string, StoredPrefabInfo>? Facts = null, int Blend = PrefabPlacer.StreetTileBlend, long Order = 0)
{
    /// <summary>Set while the group belongs to the Town sites stage, which takes it down again; null when it is the user's.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PoiGroupOrigin? Stage { get; init; }
}

/// <summary>The group the Town sites stage was asked for, and the way it faces now.</summary>
public sealed record PoiGroupOrigin(string Key, int Turn);
