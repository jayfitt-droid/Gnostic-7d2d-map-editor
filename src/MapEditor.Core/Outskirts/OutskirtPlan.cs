using System.Numerics;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Outskirts;

/// <summary>How the streets of a town's outskirts are laid out.</summary>
public enum OutskirtMethod
{
    /// <summary>Streets follow a field of directions set by the town and the hillside (<see cref="FlowStreets"/>).</summary>
    Flow,
    /// <summary>POIs are placed one at a time, each joined up by the cheapest way (<see cref="BuildingStreets"/>).</summary>
    Buildings,
}

public sealed record OutskirtOptions(OutskirtMethod Method, TownshipType Township, int Seed)
{
    /// <summary>How far the outskirts go beyond the town's street tiles, in metres. The edge is ragged: a quarter more or less.</summary>
    public float Reach { get; init; } = 340;

    /// <summary>The cells they may use, in grid metres; empty for all the ground within reach.</summary>
    public IReadOnlyList<GridRect> Land { get; init; } = [];

    /// <summary>The bridges and their ramps, which keep their own ground and roads. No street or POI goes near them but a main street.</summary>
    public IReadOnlyList<GridRect> BridgeAreas { get; init; } = [];

    /// <summary>The standing tunnels. No street or POI goes into their buffers.</summary>
    public TunnelRoom Tunnels { get; init; } = TunnelRoom.None;

    /// <summary>The ramps of those bridges.</summary>
    internal IReadOnlyList<BridgeRamp> Ramps { get; init; } = [];

    /// <summary>The most POIs the outskirts get.</summary>
    public int MaxPois { get; init; } = 150;

    /// <summary>The steepest a finished street climbs (rise over run).</summary>
    public float SteepestStreet { get; init; } = 0.1f;

    /// <summary>The steepest ground a street is laid straight up; steeper, it swings along the hillside.</summary>
    public float SteepestGround { get; init; } = 0.13f;

    /// <summary>The most lanes at the edge that are gravel.</summary>
    public int GravelLanes { get; init; } = 3;

    /// <summary>Add the cars, props and other pieces the POIs' part markers call for.</summary>
    public bool AddParts { get; init; } = true;

    /// <summary>Use a POI that the town has already only where no other fits (<see cref="TownOptions.AvoidRepeats"/>).</summary>
    public bool AvoidRepeats { get; init; }
}

/// <summary>A piece of road to draw, with the height of its surface at each point of its line.</summary>
public sealed record OutskirtRoad(IReadOnlyList<Vector2> Line, IReadOnlyList<float> Heights, float Radius, RoadType Type)
{
    public float Length
    {
        get
        {
            float length = 0;
            for (int i = 1; i < Line.Count; i++) length += Vector2.Distance(Line[i - 1], Line[i]);
            return length;
        }
    }
}

/// <summary>A POI beside a street, with its connecting roads.</summary>
/// <param name="Cells">Its footprint in grid metres.</param>
/// <param name="Ground">The dtm.raw height of its level ground.</param>
/// <param name="Drives">One road from the street to each of its car entrances that is used.</param>
public sealed record OutskirtLot(PrefabInstance Poi, GridRect Cells, int Ground, string District, IReadOnlyList<OutskirtRoad> Drives);

/// <summary>Planned outskirts, ready to build.</summary>
public sealed class OutskirtPlan
{
    public required OutskirtOptions Options { get; init; }
    public List<OutskirtRoad> Streets { get; } = [];

    /// <summary>The main streets drawn from the gateways to the edge of the land first, which the others branch off.</summary>
    public IReadOnlyList<RoadPath> MainStreets { get; set; } = [];

    /// <summary>Where the main streets end, for the highways to go on from.</summary>
    public IReadOnlyList<OutskirtGate> Gates { get; set; } = [];

    public List<OutskirtLot> Lots { get; } = [];
    public List<PrefabInstance> Parts { get; } = [];

    /// <summary>The town's street tiles, whose ground and streets the outskirts leave alone.</summary>
    public IReadOnlyList<GridRect> Tiles { get; init; } = [];

    /// <summary>Where three or more streets meet, streets that end, and separate loops, to compare layouts.</summary>
    public int Junctions { get; set; }
    public int DeadEnds { get; set; }
    public int Loops { get; set; }

    /// <summary>The length of all streets, in metres.</summary>
    public float StreetLength => Streets.Sum(s => s.Length) + MainStreets.Sum(s => s.Points.Zip(s.Points.Skip(1), Vector2.Distance).Sum());

    public GridRect Bounds
    {
        get
        {
            var bounds = GridRect.Empty;
            foreach (var lot in Lots) bounds = bounds.Union(lot.Cells);
            foreach (var road in Streets)
                foreach (var p in road.Line)
                    bounds = bounds.Union(new GridRect((int)(p.X - road.Radius), (int)(p.Y - road.Radius), (int)(p.X + road.Radius) + 1, (int)(p.Y + road.Radius) + 1));
            return bounds;
        }
    }
}
