using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Generate;

/// <summary>
/// Compares the Keep areas at the end of an edit with how they were at its start, and throws when something in them has changed (#1006).
/// Only tests and Debug builds do this. It reads the tiles that the edit touched, so it finds no change that undo would miss too.
/// </summary>
internal sealed class KeptGuard
{
    /// <summary>Off in a Release build, where <see cref="Start"/> then does nothing. The tests turn it on.</summary>
    internal static bool On { get; set; } =
#if DEBUG
        true;
#else
        false;
#endif

    /// <summary>
    /// The highways stage, Plan roads and Build roads still build in the Keep areas, so they are not checked. Remove this with
    /// <see cref="StartForRoads"/> once they keep out too.
    /// </summary>
    private const bool RoadsBuildInKeepAreas = true;

    private readonly World _world;
    private readonly KeptRegion _region;
    private readonly EditSession _session;
    private readonly PrefabLibrary _library;
    /// <summary>Tiles that an earlier part of the same edit touched, as they were when this part began.</summary>
    private readonly Dictionary<TileSnapshot, TileSnapshot> _earlier = new(ReferenceEqualityComparer.Instance);
    private readonly string[] _items;

    private KeptGuard(World world, KeptRegion region, EditSession session, PrefabLibrary library)
    {
        (_world, _region, _session, _library) = (world, region, session, library);
        foreach (var tile in session.Touched)
            if (InRegion(tile) && tile.CaptureAgain() is { } now) _earlier[tile] = now;
        _items = Items();
    }

    /// <summary>Call it before the edit changes anything. Null without Keep areas, or when it is off.</summary>
    internal static KeptGuard? Start(World world, KeptRegion? region, EditSession session, PrefabLibrary library) =>
        On && region is not null ? new(world, region, session, library) : null;

    /// <summary>The same for the edits that plan or build highways.</summary>
    internal static KeptGuard? StartForRoads(World world, KeptRegion? region, EditSession session, PrefabLibrary library) =>
        RoadsBuildInKeepAreas ? null : Start(world, region, session, library);

    /// <summary>Call it once the edit has changed everything.</summary>
    /// <exception cref="InvalidOperationException">Something in the Keep areas has changed.</exception>
    internal void Check()
    {
        foreach (var tile in _session.Touched)
        {
            if (!InRegion(tile) || _earlier.GetValueOrDefault(tile, tile).FindChange(IsKept(tile.Width)) is not var (x, z)) continue;
            string layer = ReferenceEquals(tile.Source, _world.Height) ? "ground" : ReferenceEquals(tile.Source, _world.Water) ? "water"
                : ReferenceEquals(tile.Source, _world.Roads) ? "road" : ReferenceEquals(tile.Source, _world.Biomes?.Indices) ? "biome" : "radiation";
            throw new InvalidOperationException($"\"{_session.Name}\" changed the {layer} in a Keep area, at cell {x}, {z}.");
        }
        var items = Items();
        if (_items.Except(items).FirstOrDefault() is { } gone) throw new InvalidOperationException($"\"{_session.Name}\" removed {gone} from a Keep area.");
        if (items.Except(_items).FirstOrDefault() is { } made) throw new InvalidOperationException($"\"{_session.Name}\" added {made} to a Keep area.");
        if (items.Length != _items.Length) throw new InvalidOperationException($"\"{_session.Name}\" changed how many items are in a Keep area.");
    }

    private bool InRegion(TileSnapshot tile) => tile.Source is not null && _region.Overlaps(tile.Cells.Scale(ScaleOf(tile.Width)));

    /// <summary>A cell of a coarser map is kept if any metre of it is.</summary>
    private Func<int, int, bool> IsKept(int width) => ScaleOf(width) is > 1 and var scale
        ? (x, z) => _region.Overlaps(new GridRect(x, z, x + 1, z + 1).Scale(scale)) : _region.Contains;

    private int ScaleOf(int width) => Math.Max(1, _world.Size / width);

    private string[] Items() =>
    [
        .. _world.Prefabs.Where(p => _region.Overlaps(PlacedGroupSites.Footprint(_world, p, _library)))
            .Select(p => $"{p.Name} at {p.Position} turned {p.Rotation}" + string.Concat(p.ExtraAttributes.Select(a => $", {a.Key} {a.Value}")) + (p.Group is null ? "" : $" in group {p.Group.Id}")),
        .. _world.Spawns.Where(s => _region.Contains(_world, s)).Select(s => $"a spawn point at {s.X}, {s.Y}, {s.Z} turned {s.RotationY}"),
    ];
}
