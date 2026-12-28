using System.Numerics;
using MapEditor.Core.Model;
using MapEditor.Core.Validate;

namespace MapEditor.Core.Ops;

/// <summary>
/// Which prefabs of the world are pieces of the project's tunnels, and where the tunnels lie. The records are matched once, when
/// this is made, because the map asks on every mouse move and drawing. It never changes: make a new one after each edit, undo,
/// redo and new world. A background edit keeps the prefabs on the map as they were, so the old one stays right until it ends.
/// </summary>
public sealed class TunnelOwners
{
    public static TunnelOwners None { get; } = new([], []);

    private readonly Dictionary<PrefabInstance, PlacedTunnel> _pieces;

    private TunnelOwners(Dictionary<PrefabInstance, PlacedTunnel> pieces, IReadOnlyList<TunnelOutline> outlines) =>
        (_pieces, Outlines) = (pieces, outlines);

    public static TunnelOwners Of(World? world, IReadOnlyList<PlacedTunnel> tunnels) => world is null || tunnels.Count == 0 ? None
        : new(TunnelChecks.PiecesOf(world, tunnels), [.. tunnels.Select(t => new TunnelOutline(t))]);

    /// <summary>The tunnels in the order of the project's list.</summary>
    public IReadOnlyList<TunnelOutline> Outlines { get; }

    /// <summary>How many prefabs of the world are pieces of a tunnel.</summary>
    public int PieceCount => _pieces.Count;

    /// <summary>Whether a prefab is a piece of a tunnel, which can't be picked or changed on its own.</summary>
    public bool Owns(PrefabInstance prefab) => _pieces.Count > 0 && _pieces.ContainsKey(prefab);

    public PlacedTunnel? OwnerOf(PrefabInstance prefab) => _pieces.GetValueOrDefault(prefab);

    /// <summary>
    /// The tunnel at a grid point: on the road between its openings, or on a portal. The last one in the list wins. When no
    /// tunnel is there, a near miss counts for a tunnel that is narrow on screen. <paramref name="scale"/> is the number of
    /// screen DIPs per grid metre.
    /// </summary>
    public TunnelOutline? HitTest(Vector2 grid, double scale) => Outlines.Count == 0 ? null
        : Outlines.LastOrDefault(o => o.Contains(grid)) ?? Outlines.LastOrDefault(o => o.IsNearMiss(grid, scale));
}
