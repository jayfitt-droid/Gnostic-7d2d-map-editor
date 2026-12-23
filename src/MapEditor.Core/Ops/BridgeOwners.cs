using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <summary>The bridges recorded by the Bridge tool and the Highways stage.</summary>
public sealed class BridgeOwners(IEnumerable<PlacedBridge> bridges, IEnumerable<HighwayRoad>? roads)
{
    internal IEnumerable<GroupGroundEdit.Layer> RoadLayers(World world, PrefabLibrary library) =>
        roads is List<HighwayRoad> list ? GroupGroundEdit.RoadLayers(list, world, library) : [];
    internal IEnumerable<GroupGroundEdit.Layer> ToolLayers(World world, PrefabLibrary library) =>
        bridges is List<PlacedBridge> list ? GroupGroundEdit.BridgeLayers(list, world, library) : [];

    public PlacedBridge? ToolOwner(PrefabInstance piece) => BridgeTool.Owner(bridges, piece);

    public bool IsStagePiece(PrefabInstance piece) => BridgeTool.StageOwner(roads, piece) is not null;

    public bool IsBridgePiece(PrefabInstance piece) => ToolOwner(piece) is not null || IsStagePiece(piece);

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
    /// The raised part of each built ramp, in slices, with how high each stands above the foot. A road can join a ramp
    /// only beyond them, near the foot, where the ramp is close to the ground.
    /// </summary>
    internal IEnumerable<(GridRect Rect, float Rise)> RaisedRamps(World world, PrefabLibrary library)
    {
        const int Slices = 20;
        foreach (var bridge in bridges)
            foreach (bool atStart in new[] { true, false })
            {
                var line = bridge.Where;
                float length = BridgeTool.RampLength(world, library, bridge, atStart);
                if (length <= 0) continue;
                float foot = HeightAt(length);
                for (int i = 0; i < Slices; i++)
                {
                    float from = length * i / Slices, rise = MathF.Abs(HeightAt(from) - foot);
                    if (rise >= 0.5f) yield return (Along(line, atStart, from, length * (i + 1) / Slices), rise);
                }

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
