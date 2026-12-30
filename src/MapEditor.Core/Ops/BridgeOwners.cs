using System.Numerics;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <summary>A ramp of a standing bridge, which a road can go on from.</summary>
/// <param name="Foot">The end of its line, on the ground.</param>
/// <param name="Out">The way from the deck to the foot.</param>
/// <param name="Raised">Its raised part in slices, with how high each stands above the foot.</param>
internal sealed record BridgeRamp(Vector2 Foot, Vector2 Out, IReadOnlyList<(GridRect Rect, float Rise)> Raised)
{
    /// <summary>How far beside the ramp's line a road can come and still run on into it, in metres.</summary>
    private const float Beside = 3;

    /// <summary>Whether a place lies straight ahead of the foot, beyond the ramp's round tip (or on its last metre).</summary>
    public bool IsAhead(Vector2 p) => Vector2.Dot(p - Foot, Out) > BridgeOp.Width / 2f - 1.5f && FromLine(p) <= Beside;

    /// <summary>Whether an area lies along the ramp's line, as the ramp and its deck do.</summary>
    public bool IsAlong(GridRect r) => FromLine(new((r.X0 + r.X1) / 2f, (r.Z0 + r.Z1) / 2f)) < 1;

    private float FromLine(Vector2 p) => MathF.Abs((p.X - Foot.X) * Out.Y - (p.Y - Foot.Y) * Out.X);

    /// <summary>
    /// How far from a slice of a ramp the middle of a road must stay: room for the ramp's bank (about 1:2) and the road's
    /// own, which shrink with the ramp towards its foot.
    /// </summary>
    public static float Clearance(float rise, float radius, float blend) => radius + Math.Min(rise * 10, rise * 2 + 5 + blend);
}

/// <summary>The bridges recorded by the Bridge tool and the Highways stage.</summary>
public sealed class BridgeOwners(IEnumerable<PlacedBridge> bridges, IEnumerable<HighwayRoad>? roads)
{
    /// <summary>The project's own list of Bridge tool bridges, whose records an edit can change. Null for any other list.</summary>
    internal List<PlacedBridge>? ToolList => bridges as List<PlacedBridge>;

    internal IEnumerable<GroupGroundEdit.Layer> RoadLayers(World world, PrefabLibrary library) =>
        roads is List<HighwayRoad> list ? GroupGroundEdit.RoadLayers(list, world, library) : [];
    internal IEnumerable<GroupGroundEdit.Layer> ToolLayers(World world, PrefabLibrary library) =>
        ToolList is { } list ? GroupGroundEdit.BridgeLayers(list, world, library) : [];

    public PlacedBridge? ToolOwner(PrefabInstance piece) => BridgeTool.Owner(bridges, piece);

    public bool IsStagePiece(PrefabInstance piece) => BridgeTool.StageOwner(roads, piece) is not null;

    public bool IsBridgePiece(PrefabInstance piece) => ToolOwner(piece) is not null || IsStagePiece(piece);

    /// <summary>Whether a Bridge tool bridge would have a ramp's bank on a planned tunnel's ground when it is built again.</summary>
    internal bool BanksReach(World world, PrefabLibrary library, IReadOnlyList<GridRect> ground, IReadOnlyDictionary<int, ushort> heights) =>
        bridges.Any(b => BridgeTool.BanksReach(world, library, b, ground, heights));

    /// <summary>The deck, built ramps and recorded pieces, in grid metres.</summary>
    internal IEnumerable<GridRect> Areas(World world, PrefabLibrary library)
    {
        foreach (var bridge in bridges)
        {
            var line = bridge.Where;
            var deck = line.Rect;
            yield return deck;
            // The painted road has a rounded tip beyond the end of its centreline.
            foreach (bool atStart in new[] { true, false })
            {
                float length = BridgeTool.RampLength(world, library, bridge, atStart);
                if (length > 0) yield return Along(line, atStart, 0, length + BridgeOp.Width / 2f);
            }
            foreach (var piece in bridge.Prefabs)
            {
                var rect = Footprint(piece);
                if (rect.X0 < deck.X0 || rect.X1 > deck.X1 || rect.Z0 < deck.Z0 || rect.Z1 > deck.Z1)
                    yield return rect;
            }
        }

        if (roads is not null)
            foreach (var road in roads)
                if (road.Kind == HighwayKind.Bridge)
                    foreach (var piece in road.Prefabs)
                        yield return Footprint(piece);

        GridRect Footprint(PlacedPrefab piece) => PrefabPlacer.Footprint(world, new PrefabInstance
        {
            Name = piece.Name, Position = new Int3(piece.X, piece.Y, piece.Z), Rotation = piece.Rotation,
        }, library);
    }

    /// <summary>
    /// The built ramps, each with its raised part in slices. A road can join a ramp only beyond them, near the foot, where the
    /// ramp is close to the ground.
    /// </summary>
    internal IEnumerable<BridgeRamp> Ramps(World world, PrefabLibrary library)
    {
        const int Slices = 20;
        foreach (var bridge in bridges)
            foreach (bool atStart in new[] { true, false })
            {
                var line = bridge.Where;
                float length = BridgeTool.RampLength(world, library, bridge, atStart);
                if (length <= 0) continue;
                float foot = HeightAt(length);
                var raised = new List<(GridRect Rect, float Rise)>();
                for (int i = 0; i < Slices; i++)
                {
                    float from = length * i / Slices, rise = MathF.Abs(HeightAt(from) - foot);
                    if (rise >= 0.5f) raised.Add((Along(line, atStart, from, length * (i + 1) / Slices), rise));
                }
                float outwards = atStart ? -1 : 1;
                yield return new(line.At(atStart ? line.Start - length : line.End + length), line.AlongZ ? new(0, outwards) : new(outwards, 0), raised);

                float HeightAt(float along)
                {
                    // The first cell past the deck: the ground under the deck isn't the ramp's.
                    along = Math.Max(1, along);
                    var p = line.At(atStart ? line.Start - along : line.End + along);
                    return World.HeightToMetres(world.Height[Math.Clamp((int)p.X, 0, world.Size - 1), Math.Clamp((int)p.Y, 0, world.Size - 1)]);
                }
            }
    }

    /// <summary>The strip as wide as the deck, between two distances out from one of the bridge's ends.</summary>
    private static GridRect Along(BridgeLine line, bool atStart, float from, float to)
    {
        var deck = line.Rect;
        int near = (int)MathF.Floor(from), far = (int)MathF.Ceiling(to);
        int low = atStart ? line.Start - far : line.End + near, high = atStart ? line.Start - near : line.End + far;
        return line.AlongZ ? new GridRect(deck.X0, low, deck.X1, high) : new GridRect(low, deck.Z0, high, deck.Z1);
    }
}
