using System.Numerics;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Outskirts;

namespace MapEditor.Core.Ops;

/// <summary>
/// The POIs of each town of a world, to tell which are in the same town more than once (#1055). A town is a group of street
/// tiles that touch, with the outskirts of an organic town. It is worked out once, because the map asks on every mouse move, and
/// never changes: make a new one after each edit, undo, redo, and new world or library.
/// </summary>
public sealed class TownPois
{
    public static TownPois None { get; } = new();

    private const int Cell = TownSiteStage.Cell;

    private readonly Dictionary<(int, int), List<(GridRect Rect, int Town)>> _tiles = [], _land = [];
    /// <summary>The boxes of outskirts whose land isn't known by the cell. They can reach over another town.</summary>
    private readonly List<(GridRect Rect, int Town)> _boxes = [];
    private readonly Dictionary<PrefabInstance, int> _townOf = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<int, Dictionary<string, List<PrefabInstance>>> _pois = [];
    private readonly List<PrefabInstance> _repeated = [];

    private TownPois() { }

    /// <summary>Every POI that is in its town more than once, with all its copies.</summary>
    public IReadOnlyList<PrefabInstance> Repeated => _repeated;

    public static TownPois Of(World world, PrefabLibrary library, GeneratorSettings? generator)
    {
        var groups = TownGroups.Group(world.ShownPrefabs.Select(p => TownGroups.StreetTileFootprint(world, p, library.Find(p.Name))).OfType<GridRect>());
        if (groups.Count == 0) return None;

        var towns = new Towns(groups.Count);
        var outskirts = new List<(TownOutskirts Record, int Town, IReadOnlyList<GridRect>? Land)>();
        if (generator is not null) FindOutskirts(world, library, generator, groups, towns, outskirts);

        var pois = new List<(int Town, PrefabInstance Prefab)>();
        var index = new TownPois();
        for (int i = 0; i < groups.Count; i++)
            foreach (var tile in groups[i]) Add(index._tiles, tile, towns.Of(i));
        foreach (var (record, town, land) in outskirts)
        {
            if (land is null) index._boxes.Add((record.Area, towns.Of(town)));
            else foreach (var cell in land) Add(index._land, cell, towns.Of(town));
        }

        // What the outskirts were built with is theirs, wherever it stands.
        var builtBy = new Dictionary<PlacedPrefab, int>(ReferenceEqualityComparer.Instance);
        foreach (var (record, town, _) in outskirts)
            foreach (var prefab in record.Prefabs) builtBy[prefab] = towns.Of(town);
        var listed = new Dictionary<PrefabInstance, int>(ReferenceEqualityComparer.Instance);
        foreach (var (record, prefab) in PlacedPrefab.FindMatches(world.ShownPrefabs, builtBy.Keys)) listed[prefab] = builtBy[record];

        foreach (var prefab in world.ShownPrefabs)
        {
            if (library.Find(prefab.Name) is not { } info || !RepeatedPois.Counts(info)) continue;
            int? town = listed.TryGetValue(prefab, out int own) ? own
                : index.TownAt(CentreOf(PrefabPlacer.Footprint(world, prefab, library)));
            if (town is { } found) pois.Add((found, prefab));
        }

        foreach (var town in pois.GroupBy(p => p.Town, p => p.Prefab))
        {
            var byName = new Dictionary<string, List<PrefabInstance>>(StringComparer.OrdinalIgnoreCase);
            foreach (var prefab in town)
            {
                if (!byName.TryGetValue(prefab.Name, out var copies)) byName[prefab.Name] = copies = [];
                copies.Add(prefab);
                index._townOf[prefab] = town.Key;
            }
            index._pois[town.Key] = byName;
            index._repeated.AddRange(RepeatedPois.In(town, library).SelectMany(r => r.Copies));
        }
        return index;
    }

    /// <summary>
    /// The copies of a POI in the town where its footprint's centre would be at <paramref name="spot"/>, without the prefabs in
    /// <paramref name="except"/>: the one being dragged, and those it replaces.
    /// </summary>
    public IReadOnlyList<PrefabInstance> CopiesAt(World world, PrefabInfo info, PrefabSpot spot, IReadOnlyCollection<PrefabInstance> except)
    {
        if (!RepeatedPois.Counts(info)) return [];
        var centre = CentreOf(PrefabPlacer.Footprint(world, info, spot.X, spot.Z, spot.Rotation));
        if (TownAt(centre) is not { } town || !_pois.TryGetValue(town, out var pois) || !pois.TryGetValue(info.Name, out var copies)) return [];
        return [.. copies.Where(c => !except.Contains(c))];
    }

    /// <summary>How many of a placed POI its town has, itself included. 0 for a prefab that is in no town or doesn't count.</summary>
    public int CountInTown(PrefabInstance prefab) => _townOf.TryGetValue(prefab, out int town) ? _pois[town][prefab.Name].Count : 0;

    private static Vector2 CentreOf(GridRect r) => new((r.X0 + r.X1) / 2f, (r.Z0 + r.Z1) / 2f);

    /// <summary>A street tile's own town comes before the outskirts of another, and land known by the cell before a box.</summary>
    private int? TownAt(Vector2 at)
    {
        return In(_tiles) ?? In(_land) ?? Last(_boxes);

        int? In(Dictionary<(int, int), List<(GridRect, int)>> cells) =>
            cells.TryGetValue(((int)MathF.Floor(at.X / Cell), (int)MathF.Floor(at.Y / Cell)), out var near) ? Last(near) : null;

        int? Last(List<(GridRect Rect, int Town)> areas)
        {
            for (int i = areas.Count - 1; i >= 0; i--)
                if (areas[i].Rect is var r && at.X >= r.X0 && at.X < r.X1 && at.Y >= r.Z0 && at.Y < r.Z1) return areas[i].Town;
            return null;
        }
    }

    private static void Add(Dictionary<(int, int), List<(GridRect, int)>> cells, GridRect rect, int town)
    {
        for (int z = FloorCell(rect.Z0); z <= FloorCell(rect.Z1 - 1); z++)
            for (int x = FloorCell(rect.X0); x <= FloorCell(rect.X1 - 1); x++)
            {
                if (!cells.TryGetValue((x, z), out var list)) cells[(x, z)] = list = [];
                list.Add((rect, town));
            }

        static int FloorCell(int metres) => (int)Math.Floor(metres / (double)Cell);
    }

    /// <summary>
    /// The outskirts that still have a street tile of their own, each with its town. Whether a stage town is marked as built isn't
    /// asked, because undo sets that mark only after the map and the tools are refreshed.
    /// </summary>
    private static void FindOutskirts(World world, PrefabLibrary library, GeneratorSettings generator, IReadOnlyList<IReadOnlyList<GridRect>> groups,
        Towns towns, List<(TownOutskirts, int, IReadOnlyList<GridRect>?)> found)
    {
        var byCell = new Dictionary<(int, int), int>();
        var byCorner = new Dictionary<(int, int), int>();
        for (int i = 0; i < groups.Count; i++)
            foreach (var t in groups[i])
            {
                byCell[((t.X0 + t.X1) / 2 / Cell, (t.Z0 + t.Z1) / 2 / Cell)] = i;
                byCorner[(t.X0, t.Z0)] = i;
            }

        foreach (var site in generator.Sites)
            if (site.Outskirts is { } record)
                Join(record, site.TileCells, byCell, site.Land is { Count: > 0 } ? TownsDraft.LandOf(site) : null);
        foreach (var record in OutskirtStage.Standing(world, library, generator.DrawnOutskirts))
            Join(record, record.Tiles.Select(t => (t[0], t[1])), byCorner, null);

        // The town's own tiles can be in several groups, if one between them was deleted.
        void Join(TownOutskirts record, IEnumerable<(int, int)> own, Dictionary<(int, int), int> tiles, IReadOnlyList<GridRect>? land)
        {
            int? town = null;
            foreach (var key in own)
                if (tiles.TryGetValue(key, out int group))
                {
                    if (town is { } first) towns.Join(first, group);
                    else town = group;
                }
            if (town is { } joined) found.Add((record, joined, land));
        }
    }

    /// <summary>Which groups of tiles are one town.</summary>
    private sealed class Towns(int groups)
    {
        private readonly int[] _joined = [.. Enumerable.Range(0, groups)];

        public int Of(int group)
        {
            while (_joined[group] != group) group = _joined[group];
            return group;
        }

        public void Join(int a, int b) => _joined[Of(b)] = Of(a);
    }
}
