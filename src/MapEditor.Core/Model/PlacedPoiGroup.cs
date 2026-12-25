using System.Text.Json;
using System.Text.Json.Serialization;
using MapEditor.Core.Edit;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Model;

/// <summary>One placed group. Members and snapshots share this record until the group is edited.</summary>
public sealed record PlacedPoiGroup(Guid Id, string Name, int Ground, byte[] GroundRecord,
    IReadOnlyDictionary<string, StoredPrefabInfo>? Facts = null, int Blend = PrefabPlacer.StreetTileBlend, long Order = 0)
{
    /// <summary>Set while the group belongs to the Town sites stage, which takes it down again; null when it is the user's.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PoiGroupOrigin? Stage { get; init; }

    /// <summary>
    /// Where a piece was removed or replaced with a smaller one, in grid metres. The ground there is still level, so these
    /// areas stay in the group's site (<see cref="PlacedGroupSites"/>). Null when every piece is as it was placed.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull), JsonConverter(typeof(EmptiedAreasConverter))]
    public IReadOnlyList<GridRect>? EmptiedAreas { get; init; }
}

/// <summary>Writes each area as [x0, z0, x1, z1]. A value that isn't an area is left out, so a damaged one can't stop a load.</summary>
internal sealed class EmptiedAreasConverter : JsonConverter<IReadOnlyList<GridRect>>
{
    public override IReadOnlyList<GridRect>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        if (document.RootElement.ValueKind != JsonValueKind.Array) return null;
        var areas = new List<GridRect>();
        foreach (var item in document.RootElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Array || item.GetArrayLength() != 4) continue;
            var sides = item.EnumerateArray()
                .Select(side => side.ValueKind == JsonValueKind.Number && side.TryGetInt32(out int value) ? value : (int?)null).ToArray();
            if (sides is [{ } x0, { } z0, { } x1, { } z1]) areas.Add(new(x0, z0, x1, z1));
        }
        return areas;
    }

    public override void Write(Utf8JsonWriter writer, IReadOnlyList<GridRect> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var area in value) JsonSerializer.Serialize(writer, new[] { area.X0, area.Z0, area.X1, area.Z1 });
        writer.WriteEndArray();
    }
}

/// <summary>The group the Town sites stage was asked for, and the way it faces now.</summary>
public sealed record PoiGroupOrigin(string Key, int Turn);
