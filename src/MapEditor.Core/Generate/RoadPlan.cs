using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json.Serialization;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Generate;

/// <summary>The stage's saved routes. Replacing this immutable value makes each plan edit undoable.
/// Building a saved plan uses the current highway wreck setting instead of its saved value.</summary>
public sealed record RoadPlan(int Seed, bool DeckWrecks, ImmutableArray<PlannedRoad> Roads,
    ImmutableArray<RoadPlanPoint> Unconnected, ImmutableArray<string> Notes);

/// <summary>Grid coordinates in metres, with Z measured from the south.</summary>
public readonly record struct RoadPlanPoint(float X, float Z)
{
    internal RoadPlanPoint(Vector2 point) : this(point.X, point.Y) { }
    internal Vector2 ToVector() => new(X, Z);
}

/// <summary>The control points, exact sampled line and which ends must still meet a town exit.
/// A crossing groups a bridge with its approaches. <see cref="JoinedByHand"/> marks a road dragged from a town to a
/// road: on Re-roll, the stage runs no other country roads from that town.</summary>
public sealed record PlannedRoad(HighwayKind Kind, ImmutableArray<RoadPlanPoint> Points, ImmutableArray<RoadPlanPoint> Line,
    bool StartsAtTown, bool EndsAtTown, PlannedRoadBridge? Bridge = null, int? Crossing = null, bool Removed = false, bool Pinned = false,
    bool JoinedByHand = false)
{
    /// <summary>The road goes on from a kept road at the edge of a Keep area, which must still end there (#1006).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool StartsAtKeptRoad { get; init; }

    /// <summary>As <see cref="StartsAtKeptRoad"/>, for its other end.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool EndsAtKeptRoad { get; init; }
}

/// <summary>Bridge geometry saved independently of the installed prefab library.</summary>
public sealed record PlannedRoadBridge(bool AlongZ, int Line, int Start, int Pieces, int Y)
{
    internal BridgePlan WithKit(BridgeKit kit) => new(kit, AlongZ, Line, Start, Pieces, Y);
}

/// <summary>Tracks the latest pointer request while a previous route search finishes.</summary>
public sealed class LatestRoadSearch
{
    public sealed record Request(RoadPlanPoint Via, int? TargetTown, int? TargetRoad);

    public Request? Current { get; private set; }

    public void Set(RoadPlanPoint via, int? targetTown, int? targetRoad = null)
    {
        var request = new Request(via, targetTown, targetRoad);
        if (request != Current) Current = request;
    }

    public void Clear() => Current = null;

    public bool IsCurrent(Request? request) => request is not null && ReferenceEquals(request, Current);
}
