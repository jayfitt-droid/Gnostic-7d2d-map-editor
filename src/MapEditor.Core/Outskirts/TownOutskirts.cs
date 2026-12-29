using System.Text.Json.Serialization;
using MapEditor.Core.Edit;
using MapEditor.Core.Generate;

namespace MapEditor.Core.Outskirts;

/// <summary>Where an organic town's main street or link road leaves its outskirts, for the roads that go on from there.</summary>
/// <param name="X">The south-west corner of the gateway tile it leaves from, in grid metres, with <paramref name="Z"/>.</param>
/// <param name="Dir">The side of the tile: 0 north, 1 east, 2 south, 3 west.</param>
/// <param name="Heading">The way it runs at its end, as <paramref name="Dir"/>.</param>
/// <param name="EndX">Its end at the edge of the outskirts, in grid metres, with <paramref name="EndZ"/>.</param>
public sealed record OutskirtGate(int X, int Z, int Dir, int Heading, float EndX, float EndZ);

/// <summary>The outskirts built round a town: what roads need to know, and what it takes to remove them again.</summary>
public sealed class TownOutskirts : IOrderedGround
{
    /// <summary>The land they stand on, in grid metres.</summary>
    [JsonConverter(typeof(GridRectConverter))]
    public GridRect Area { get; set; } = GridRect.Empty;

    [JsonConverter(typeof(JsonStringEnumConverter<OutskirtMethod>))]
    public OutskirtMethod Style { get; set; }

    public List<OutskirtGate> Gates { get; set; } = [];

    /// <summary>
    /// The south-west corners (x, z in grid metres) of the street tiles of a town drawn with the Town tool: the outskirts are
    /// a town's for as long as one of them stands. Empty for a town of the stage, whose site has its cells.
    /// </summary>
    public List<int[]> Tiles { get; set; } = [];

    /// <summary>The POIs and parts, as placed.</summary>
    public List<PlacedPrefab> Prefabs { get; set; } = [];

    /// <summary>The ground and roads they changed (see <see cref="GroundRecord"/>).</summary>
    public byte[] Ground { get; set; } = [];

    /// <summary>The ground beside its prefabs that slopes to what came back when something under it was taken down (<see cref="IOrderedGround.Tail"/>, #1006).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? Tail { get; set; }

    /// <summary>When it was built among the roads, POIs and organic towns (<see cref="IOrderedGround"/>), or 0 in a project without Keep areas (#1006).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int BuildOrder { get; set; }

    public TownOutskirts Clone() => new()
    {
        Area = Area, Style = Style, Gates = [.. Gates], Tiles = [.. Tiles.Select(t => (int[])t.Clone())],
        Prefabs = [.. Prefabs.Select(p => p.Clone())], Ground = Ground, Tail = Tail, BuildOrder = BuildOrder,
    };

    /// <summary>Whether a street tile is one of the town's own.</summary>
    internal bool Owns(GridRect tile) => Tiles.Any(t => t[0] == tile.X0 && t[1] == tile.Z0);

    /// <summary>Saved as [x0, z0, x1, z1].</summary>
    private sealed class GridRectConverter : JsonConverter<GridRect>
    {
        public override GridRect Read(ref System.Text.Json.Utf8JsonReader reader, Type typeToConvert, System.Text.Json.JsonSerializerOptions options) =>
            System.Text.Json.JsonSerializer.Deserialize<int[]>(ref reader, options) is [int x0, int z0, int x1, int z1] ? new(x0, z0, x1, z1) : GridRect.Empty;

        public override void Write(System.Text.Json.Utf8JsonWriter writer, GridRect value, System.Text.Json.JsonSerializerOptions options) =>
            System.Text.Json.JsonSerializer.Serialize(writer, new[] { value.X0, value.Z0, value.X1, value.Z1 }, options);
    }
}
