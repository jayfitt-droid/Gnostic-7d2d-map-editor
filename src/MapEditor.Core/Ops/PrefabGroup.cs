using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Localization;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <summary>The horizontal destinations of a selected group, including the prefabs that ride with it.</summary>
public sealed record GroupLayout(
    IReadOnlyList<(PrefabInstance Prefab, PrefabSpot Spot)> Prefabs,
    IReadOnlyList<(SpawnPoint Spawn, double X, double Z, float Rotation)> Spawns);

/// <summary>The new map objects from a paste, or the reason the drop was blocked.</summary>
public sealed record GroupPasteResult(string? Problem, IReadOnlyList<PrefabInstance> Prefabs, IReadOnlyList<SpawnPoint> Spawns)
{
    public PrefabInstance? GroupSelection { get; init; }

    /// <summary>How many prefabs the paste removed.</summary>
    public int Replaced { get; init; }

    /// <summary>The status message, with the number of prefabs that were left out of the copy.</summary>
    public string Describe(int skipped) =>
        "Pasted " + ToolCardText.Count(Prefabs.Count + Spawns.Count, "item") +
        (skipped == 0 ? "" : $"; skipped {ToolCardText.Count(skipped, "prefab")} this world can't use") +
        (Replaced == 0 ? "" : ". " + PrefabGroup.ReplacedText(Replaced));
}

/// <summary>What a drop would do: where the items go, the reason it is blocked, and the prefabs it would remove with their footprints.</summary>
public sealed record GroupDropPreview(GroupLayout Layout, string? Problem, IReadOnlyDictionary<PrefabInstance, GridRect> Replaced);

/// <summary>Captures a map selection and its riders before any of them move.</summary>
public sealed class PrefabGroup
{
    private readonly World _world;
    private readonly PrefabLibrary _library;
    private readonly Func<PrefabInstance, bool> _isBridgePiece;
    private readonly HashSet<PrefabInstance> _prefabs;
    private readonly PrefabInstance[] _selectedPrefabs; // Without the riders that only come along.
    private readonly SpawnPoint[] _spawns;
    private readonly IReadOnlyDictionary<PrefabInstance, PrefabInstance> _riders;
    private readonly IReadOnlyDictionary<PrefabInstance, int>? _prefabHeightOffsets;
    private readonly IReadOnlyDictionary<SpawnPoint, float>? _spawnHeightOffsets;
    private readonly (double X, double Z) _centre;
    private readonly BridgeOwners? _bridges;
    private readonly List<WildernessPoi>? _wilderness;
    private readonly List<PlacedTunnel>? _tunnels;
    private readonly Dictionary<(PlacedPoiGroup Group, int Turns), PlacedGroupSites.Site> _sites = new();

    // The last preview, and the world it was made for. A drop never uses them.
    private readonly List<Standing> _seen = [];
    private int _seenHeight = -1;
    private (GroupDropPreview Preview, int Steps, bool InPlace, bool Flatten)? _lastPreview;
    private (PlacedPoiGroup[] Groups, GroupGroundEdit.GroundPreview? Ground)? _restored;

    public PrefabGroup(World world, PrefabLibrary library, IEnumerable<PrefabInstance> prefabs, IEnumerable<SpawnPoint> spawns,
        Func<PrefabInstance, bool>? isBridgePiece = null, BridgeOwners? bridges = null, List<WildernessPoi>? wilderness = null,
        bool shown = false, List<PlacedTunnel>? tunnels = null)
        : this(world, library, prefabs, spawns, isBridgePiece, null, null, null, bridges, wilderness, shown, tunnels)
    {
    }

    internal PrefabGroup(World world, PrefabLibrary library, IEnumerable<PrefabInstance> prefabs, IEnumerable<SpawnPoint> spawns,
        Func<PrefabInstance, bool>? isBridgePiece, IReadOnlyDictionary<PrefabInstance, PrefabInstance>? riders,
        IReadOnlyDictionary<PrefabInstance, int>? prefabHeightOffsets, IReadOnlyDictionary<SpawnPoint, float>? spawnHeightOffsets, BridgeOwners? bridges = null,
        List<WildernessPoi>? wilderness = null, bool shown = false, List<PlacedTunnel>? tunnels = null)
    {
        _world = world;
        _bridges = bridges;
        _wilderness = wilderness;
        _tunnels = tunnels;
        _library = library;
        _isBridgePiece = isBridgePiece ?? (_ => false);
        var selected = prefabs.ToHashSet();
        var selectedSpawns = spawns.ToHashSet();
        var selectedGroups = selected.Select(p => p.Group).OfType<PlacedPoiGroup>().ToHashSet();
        IReadOnlyList<PrefabInstance> source = shown ? world.ShownPrefabs : world.Prefabs;
        _prefabs = riders is null ? source.Where(p => selected.Contains(p) ||
            p.Group is { } group && selectedGroups.Contains(group)).ToHashSet() : selected;
        _selectedPrefabs = _prefabs.ToArray();
        _spawns = riders is null ? (shown ? world.ShownSpawns : world.Spawns).Where(selectedSpawns.Contains).ToArray() : selectedSpawns.ToArray();
        _riders = riders ?? PlacedGroupSites.CaptureRiders(world, library, source, _prefabs);
        _prefabs.UnionWith(_riders.Keys);
        _prefabHeightOffsets = prefabHeightOffsets;
        _spawnHeightOffsets = spawnHeightOffsets;

        var footprints = _prefabs.Select(p => PlacedGroupSites.Footprint(world, p, library))
            .Concat(selectedGroups.SelectMany(g => g.EmptiedAreas ?? [])).ToArray();
        double half = world.Size / 2;
        if (footprints.Length == 0 && _spawns.Length > 0)
            _centre = (_spawns.Average(s => (double)s.X), _spawns.Average(s => (double)s.Z));
        else if (footprints.Length > 0)
            _centre = (
                (footprints.Select(r => r.X0 - half).Concat(_spawns.Select(s => (double)s.X)).Min() +
                 footprints.Select(r => r.X1 - half).Concat(_spawns.Select(s => (double)s.X)).Max()) / 2,
                (footprints.Select(r => r.Z0 - half).Concat(_spawns.Select(s => (double)s.Z)).Min() +
                 footprints.Select(r => r.Z1 - half).Concat(_spawns.Select(s => (double)s.Z)).Max()) / 2);
    }

    internal PrefabInstance? ParentOf(PrefabInstance prefab) => _riders.GetValueOrDefault(prefab);

    /// <summary>The integer delta that puts the centre of the group under a point in world metres.</summary>
    public (int X, int Z) DeltaTo(double x, double z) => ((int)Math.Round(x - _centre.X), (int)Math.Round(z - _centre.Z));

    /// <summary>
    /// Finds footprints and spawn positions wholly inside the box, in grid metres with Z north. A part that belongs to
    /// another prefab is left out: it moves with that prefab.
    /// </summary>
    public static (IEnumerable<PrefabInstance> Prefabs, IEnumerable<SpawnPoint> Spawns) InBox(
        World world, PrefabLibrary library, double x0, double z0, double x1, double z1,
        Func<PrefabInstance, bool>? exclude = null)
    {
        double left = Math.Min(x0, x1), right = Math.Max(x0, x1);
        double bottom = Math.Min(z0, z1), top = Math.Max(z0, z1);
        int half = world.Size / 2;
        bool Inside(PrefabInstance p)
        {
            var r = PlacedGroupSites.Footprint(world, p, library);
            return r.X0 >= left && r.Z0 >= bottom && r.X1 <= right && r.Z1 <= top && exclude?.Invoke(p) != true;
        }
        var prefabs = world.ShownPrefabs;
        var groups = prefabs.Where(p => p.Group is not null).GroupBy(p => p.Group!)
            .Where(g => g.All(Inside)).SelectMany(g => g);
        var ungrouped = prefabs.Where(p => p.Group is null && Inside(p)).ToList();
        bool IsPart(PrefabInstance p) => library.Find(p.Name) is { IsPart: true };
        // Finding the riders reads every prefab in the world, so skip it when the box holds no parts.
        if (ungrouped.Any(IsPart))
        {
            var riders = PlacedGroupSites.CaptureRiders(world, library, prefabs, prefabs);
            ungrouped.RemoveAll(p => IsPart(p) && riders.ContainsKey(p));
        }
        return (
            groups.Concat(ungrouped),
            world.ShownSpawns.Where(s => s.X + half >= left && s.Z + half >= bottom && s.X + half <= right && s.Z + half <= top));
    }

    /// <summary>
    /// Applies one horizontal delta and a turn about the group's centre. A step is 90 degrees for a group with
    /// prefabs, or 45 degrees for a spawn-only group, as in Select. Positive steps turn counter-clockwise.
    /// </summary>
    public GroupLayout Layout(int dx, int dz, int steps, int snap = 0)
    {
        int turns = steps & 3;
        var (cos, sin) = (_prefabs.Count, turns) switch
        {
            (0, _) => (Math.Cos((steps & 7) * Math.PI / 4), Math.Sin((steps & 7) * Math.PI / 4)),
            (_, 1) => (0d, 1d),
            (_, 2) => (-1d, 0d),
            (_, 3) => (0d, -1d),
            _ => (1d, 0d),
        };
        double offsetX = _centre.X - (_centre.X * cos - _centre.Z * sin);
        double offsetZ = _centre.Z - (_centre.X * sin + _centre.Z * cos);
        if (_prefabs.Count > 0)
        {
            // A tie shifts the centre by half a cell on that axis. Use the centre's half of the cell
            // to break the tie in the opposite direction on the inverse turn, even with fractional spawns.
            offsetX = _centre.X - Math.Floor(_centre.X) < 0.5 ? Math.Floor(offsetX + 0.5) : Math.Ceiling(offsetX - 0.5);
            offsetZ = _centre.Z - Math.Floor(_centre.Z) < 0.5 ? Math.Floor(offsetZ + 0.5) : Math.Ceiling(offsetZ - 0.5);
        }
        offsetX += dx;
        offsetZ += dz;
        var prefabs = new List<(PrefabInstance, PrefabSpot)>(_prefabs.Count);
        foreach (var p in _prefabs)
        {
            var (sx, sz) = _library.Find(p.Name)?.Footprint(p.Rotation) ?? (1, 1);
            int x = p.Position.X, z = p.Position.Z;
            (x, z) = turns switch
            {
                1 => (-z - sz, x),
                2 => (-x - sx, -z - sz),
                3 => (z, -x - sx),
                _ => (x, z),
            };
            prefabs.Add((p, new PrefabSpot(x + (int)offsetX, p.Position.Y, z + (int)offsetZ, (p.Rotation + turns) & 3)));
        }
        // Snap one root against a street tile and give the same correction to every member.
        if (snap > 0 && !_prefabs.Any(p => p.Group is not null) && (_prefabHeightOffsets is not null || dx != 0 || dz != 0 || turns != 0))
        {
            var (sx, sz) = SnapDelta(prefabs, snap);
            offsetX += sx;
            offsetZ += sz;
            for (int i = 0; i < prefabs.Count; i++)
            {
                var (p, spot) = prefabs[i];
                prefabs[i] = (p, spot with { X = spot.X + sx, Z = spot.Z + sz });
            }
        }
        int degrees = steps * (_prefabs.Count > 0 ? 90 : 45);
        return new GroupLayout(prefabs, _spawns.Select(s => (s,
            s.X * cos - s.Z * sin + offsetX, s.X * sin + s.Z * cos + offsetZ,
            degrees == 0 ? s.RotationY : ((s.RotationY - degrees) % 360 + 360) % 360)).ToArray());
    }

    private (int X, int Z) SnapDelta(IEnumerable<(PrefabInstance Prefab, PrefabSpot Spot)> prefabs, int snap)
    {
        var ignore = _prefabHeightOffsets is null ? _prefabs : null;
        var roots = prefabs.Where(t => !_riders.ContainsKey(t.Prefab))
            .Select(t => (t.Spot, Info: _library.Find(t.Prefab.Name))).ToArray();
        int half = _world.Size / 2;
        var tiles = TilesNear(roots.Where(r => r.Info is not null)
            .Select(r => PrefabPlacer.Footprint(_world, r.Info!, r.Spot.X, r.Spot.Z, r.Spot.Rotation)), snap, ignore);
        if (tiles.Count == 0) return (0, 0);
        foreach (var (spot, info) in roots)
            if (info is { IsStreetTile: true } && PrefabPlacer.SnapTileCorner(_world, _library,
                    spot.X + half + PrefabPlacer.StreetTileSize / 2f, spot.Z + half + PrefabPlacer.StreetTileSize / 2f, null, tiles)
                is { } corner)
                return (corner.X - spot.X, corner.Z - spot.Z);
        foreach (var (spot, info) in roots)
            if (info is not null && PrefabPlacer.SnapToTileEdge(_world, _library, info, spot, snap, null, tiles) is { } edge &&
                (edge.X != spot.X || edge.Z != spot.Z))
                return (edge.X - spot.X, edge.Z - spot.Z);
        return (0, 0);
    }

    /// <summary>The standing street tiles close enough to snap one of the roots, found in one pass through the world.</summary>
    private List<PrefabInstance> TilesNear(IEnumerable<GridRect> roots, int snap, HashSet<PrefabInstance>? ignore)
    {
        var tiles = new List<PrefabInstance>();
        var area = roots.Aggregate(GridRect.Empty, (bounds, r) => bounds.Union(r));
        if (area.IsEmpty) return tiles;
        // A street tile follows the grid of a tile whose centre is up to two tiles away.
        int reach = Math.Max(snap, 3 * PrefabPlacer.StreetTileSize);
        area = new GridRect(area.X0 - reach, area.Z0 - reach, area.X1 + reach, area.Z1 + reach);
        foreach (var p in _world.Prefabs)
            if (PrefabPlacer.KindOf(p, _library.Find(p.Name)) == true && ignore?.Contains(p) != true &&
                GroupGroundEdit.Overlaps(area, PlacedGroupSites.Footprint(_world, p, _library)))
                tiles.Add(p);
        return tiles;
    }

    private sealed record Target(PrefabInstance Prefab, PrefabSpot Spot, PrefabInfo Info, GridRect Cells);

    private Target[] Targets(GroupLayout layout) => layout.Prefabs.Select(t =>
    {
        var info = _library.Find(t.Prefab.Name)!;
        return new Target(t.Prefab, t.Spot, info,
            PrefabPlacer.Footprint(_world, info, t.Spot.X, t.Spot.Z, t.Spot.Rotation));
    }).ToArray();

    private sealed record Landing(PlacedPoiGroup Group, PlacedGroupSites.Site Site, PoiGroupPlan Plan, IReadOnlyList<GridRect>? EmptiedAreas);

    /// <summary>Whether a landing's centre is where the group stands now, give or take the rounding of a turn.</summary>
    private bool StaysPut(Landing landing)
    {
        var from = PlacedGroupSites.For(_world, _library, landing.Group, _prefabs.Where(p => p.Group == landing.Group)).Bounds;
        var to = landing.Site.Bounds;
        const int slack = 2 * 25;
        return Math.Abs(from.X0 + from.X1 - to.X0 - to.X1) <= slack && Math.Abs(from.Z0 + from.Z1 - to.Z0 - to.Z1) <= slack;
    }

    private Landing[] GroupLandings(Target[] targets, int turns, IReadOnlySet<PrefabInstance> moving, bool replaceCovered = true, bool turnInPlace = false)
    {
        var placer = new PoiGroupPlacer(_world, _library, bridges: _bridges, tunnels: _tunnels);
        return targets.Where(t => t.Prefab.Group is not null).GroupBy(t => t.Prefab.Group!).Select(group =>
        {
            var first = group.First();
            var emptied = PlacedGroupSites.MoveAreas(group.Key.EmptiedAreas, turns, PlacedGroupSites.Footprint(_world, first.Prefab, _library), first.Cells);
            var bounds = group.Select(t => t.Cells).Concat(emptied ?? []).Aggregate(GridRect.Empty, (box, r) => box.Union(r));
            if (!_sites.TryGetValue((group.Key, turns & 3), out var site))
            {
                var original = PlacedGroupSites.For(_world, _library, group.Key, group.Select(t => t.Prefab));
                _sites[(group.Key, turns & 3)] = site = original.Turned(turns, bounds);
            }
            site = site with { Bounds = bounds };
            int blend = turnInPlace ? Math.Max(group.Key.Blend, PrefabPlacer.StreetTileBlend) : PrefabPlacer.StreetTileBlend;
            var plan = placer.CheckSite(site, group.Where(t => t.Info.IsStreetTile).Select(t => t.Cells).ToArray(),
                moving, _isBridgePiece, replaceCovered, blend);
            return new Landing(group.Key, site, plan, emptied);
        }).ToArray();
    }

    /// <summary>
    /// Shows what a drop there that replaces covered prefabs would do, without writing to the world. A blocked drop
    /// replaces nothing.
    /// </summary>
    public GroupDropPreview Preview(int dx, int dz, int turns, int snap = 0, bool flatten = true)
    {
        ForgetStalePreview();
        var layout = Layout(dx, dz, turns, snap);
        bool inPlace = dx == 0 && dz == 0;
        // The pointer often moves less than a metre, and a snapped group stays where it is.
        if (_lastPreview is { } last && last.Steps == turns && last.InPlace == inPlace && last.Flatten == flatten &&
            last.Preview.Layout.Prefabs.SequenceEqual(layout.Prefabs) && last.Preview.Layout.Spawns.SequenceEqual(layout.Spawns))
            return last.Preview;
        var (problem, drop) = Check(layout, dx, dz, turns, flatten, replaceCovered: true, paste: _prefabHeightOffsets is not null);
        var replaced = new Dictionary<PrefabInstance, GridRect>();
        if (drop is not null)
            foreach (var p in drop.Removed) replaced.Add(p, PlacedGroupSites.Footprint(_world, p, _library));
        var preview = new GroupDropPreview(layout, problem, replaced);
        _lastPreview = (preview, turns, inPlace, flatten);
        return preview;
    }

    private readonly record struct Standing(PrefabInstance Prefab, string Name, Int3 Position, int Rotation, PlacedPoiGroup? Group)
    {
        internal bool Is(PrefabInstance p) => ReferenceEquals(Prefab, p) && Position == p.Position && Rotation == p.Rotation &&
            ReferenceEquals(Group, p.Group) && Name == p.Name;
    }

    /// <summary>Drops the last preview if a prefab or the ground has changed since.</summary>
    private void ForgetStalePreview()
    {
        var prefabs = _world.Prefabs;
        bool same = _seenHeight == _world.Height.Version && _seen.Count == prefabs.Count;
        for (int i = 0; same && i < prefabs.Count; i++) same = _seen[i].Is(prefabs[i]);
        if (same) return;
        ForgetPreview();
        _seenHeight = _world.Height.Version;
        _seen.AddRange(prefabs.Select(p => new Standing(p, p.Name, p.Position, p.Rotation, p.Group)));
    }

    private void ForgetPreview()
    {
        _seen.Clear();
        _seenHeight = -1;
        _lastPreview = null;
        _restored = null;
    }

    public IReadOnlySet<PrefabInstance> MovingPrefabs => _prefabs;
    public int ReplacedCount { get; private set; }

    internal static string ReplacedText(int count) => $"Replaced {ToolCardText.Count(count, "prefab")}.";

    /// <summary>The status message after a move, or null when there is nothing to say: only loose items moved, and they replaced nothing.</summary>
    public string? DescribeMove(string moved) => ReplacedCount > 0 || _prefabs.Any(p => p.Group is not null)
        ? $"Moved {moved}. {ReplacedText(ReplacedCount)}" : null;

    /// <summary>Moves or turns the whole group in one edit. Returns the reason if the destination is blocked.</summary>
    public string? Apply(int dx, int dz, int steps, bool flatten, bool replaceCovered, EditSession session, int snap = 0) =>
        Land(dx, dz, steps, flatten, replaceCovered, session, snap, null, null);

    /// <summary>Inserts the clipboard group, using the same landing rules as a move.</summary>
    public GroupPasteResult Paste(int dx, int dz, int steps, bool flatten, EditSession session, int snap = 0)
    {
        if (_prefabHeightOffsets is null) throw new InvalidOperationException("This group is a map selection.");
        List<PrefabInstance> prefabs = [];
        List<SpawnPoint> spawns = [];
        string? problem = Land(dx, dz, steps, flatten, replaceCovered: true, session, snap, prefabs, spawns);
        var sourceGroups = _prefabs.Select(GroupOf).Distinct().ToArray();
        return new GroupPasteResult(problem, prefabs, spawns)
        {
            Replaced = ReplacedCount,
            GroupSelection = spawns.Count == 0 && sourceGroups is [not null] ? prefabs.FirstOrDefault(p => p.Group is not null) : null,
        };
    }

    private PlacedPoiGroup? GroupOf(PrefabInstance p) => p.Group ?? _riders.GetValueOrDefault(p)?.Group;

    /// <summary>A drop that nothing blocks.</summary>
    /// <param name="Covered">What the footprints and sites cover. <paramref name="Removed"/> adds what stands on it.</param>
    /// <param name="WholeGroups">The placed groups that the landing groups replace.</param>
    /// <param name="Turning">The groups that turn about their own centre.</param>
    /// <param name="Levels">Each landing group's plan at its new height.</param>
    private sealed record Drop((SpawnPoint Spawn, double X, double Z, float Rotation)[] Spawns, Target[] Targets, Target[] Loose,
        Landing[] Landings, HashSet<PrefabInstance> Covered, HashSet<PrefabInstance> Removed, HashSet<PlacedPoiGroup> WholeGroups,
        HashSet<PlacedPoiGroup> Restoring, HashSet<PlacedPoiGroup> Turning, HashSet<PrefabInstance> Leaving, GroupGroundEdit Edit,
        IReadOnlyDictionary<PlacedPoiGroup, PoiGroupPlan> Levels);

    // A group that turns about its own centre keeps its height, and the band that height needs.
    private static int BlendOf(Landing landing, HashSet<PlacedPoiGroup> turning) => turning.Contains(landing.Group)
        ? Math.Max(landing.Group.Blend, PrefabPlacer.StreetTileBlend) : PrefabPlacer.StreetTileBlend;

    /// <summary>
    /// The checks of a drop, for the preview and the drop itself. Writes nothing. Returns the reason if the drop is
    /// blocked, or neither a reason nor a drop when nothing would move.
    /// </summary>
    private (string? Problem, Drop? Drop) Check(GroupLayout layout, int dx, int dz, int steps, bool flatten, bool replaceCovered, bool paste)
    {
        bool turnInPlace = !paste && dx == 0 && dz == 0;
        if (turnInPlace && steps % (_prefabs.Count > 0 ? 4 : 8) == 0) return default;
        if (!paste && MovementProblem() is { } problem) return (problem, null);
        // A spawn point is stored as a float. Round first, so the bounds check and the terrain lookup use the stored place.
        var spawns = layout.Spawns.Select(t => (t.Spawn, X: (double)(float)t.X, Z: (double)(float)t.Z, t.Rotation)).ToArray();
        // Snapping can bring the group back to where it started: that is no move, so leave heights and undo alone.
        if (!paste && layout.Prefabs.All(t => t.Spot.X == t.Prefab.Position.X && t.Spot.Z == t.Prefab.Position.Z &&
                                              t.Spot.Rotation == t.Prefab.Rotation) &&
            spawns.All(t => t.X == t.Spawn.X && t.Z == t.Spawn.Z && t.Rotation == t.Spawn.RotationY))
            return default;
        var moving = paste ? [] : _prefabs;
        double half = _world.Size / 2;
        if (spawns.Any(t => t.X + half < 0 || t.Z + half < 0 ||
                            t.X + half >= _world.Size || t.Z + half >= _world.Size))
            return (paste ? "The paste would put a spawn point outside the map." : "The selection would move a spawn point outside the map.", null);

        var targets = Targets(layout);
        if (targets.Any(t => t.Cells != t.Cells.Clamp(_world.Size, _world.Size)))
            return (paste ? "The paste would put a prefab outside the map." : "The selection would move a prefab outside the map.", null);

        var landings = GroupLandings(targets, steps, moving, replaceCovered, turnInPlace);
        if (landings.Select(l => l.Plan.Blocked).FirstOrDefault(p => p is not null) is { } blocked) return (blocked, null);
        var covered = landings.SelectMany(l => l.Plan.Replaced.Keys).ToHashSet();
        if (!replaceCovered && covered.Count > 0)
        {
            var blockers = covered.Select(p => (object?)p.Group ?? p).Distinct().ToArray();
            string first = blockers[0] is PlacedPoiGroup group ? group.Name : ((PrefabInstance)blockers[0]).Name;
            string more = blockers.Length > 1 ? $" and {blockers.Length - 1} more" : "";
            return ($"The group would turn onto {first}{more}. Drag the group and press Q or E to place it turned.", null);
        }
        var loose = targets.Where(t => GroupOf(t.Prefab) is null).ToArray();
        if (_tunnels is { Count: > 0 } && loose.Any(t => !t.Info.IsPart && PrefabPlacer.TooCloseToTunnel(_tunnels, t.Cells, t.Info,
                flatten, paste ? null : PrefabPlacer.Footprint(_world, t.Prefab, _library))))
            return (paste ? LocalizedText.Shared.Get("Tunnel_NearPaste") : LocalizedText.Shared.Get("Tunnel_NearSelection"), null);
        var standing = StandingUnder(loose, moving);
        if (replaceCovered)
            covered.UnionWith(standing.SelectMany(s => s.Targets.Where(i => s.Tile is { } tile && !loose[i].Info.IsPart &&
                    loose[i].Info.IsStreetTile == tile && PrefabPlacer.CentreInside(s.KnownCells, loose[i].Cells))
                .Select(i => (Target: i, s.Prefab))).OrderBy(t => t.Target).Select(t => t.Prefab));
        var wholeGroups = landings.SelectMany(l => l.Plan.Replaced.Keys).Select(p => p.Group).OfType<PlacedPoiGroup>().ToHashSet();
        if (covered.FirstOrDefault(p => p.Group is { } group && !wholeGroups.Contains(group)) is { } member)
            return (PrefabPlacer.GroupBlocked(member.Group!), null);

        PrefabInstance? turnBlocker = null;
        foreach (var (p, info, cells, _, _, under) in standing)
        {
            if (!under.Any(i => Overlaps(loose[i].Cells, cells))) continue;
            if (_isBridgePiece(p)) return ("The selection would overlap a bridge.", null);
            if (info?.IsBridge == true &&
                (!covered.Contains(p) || !targets.Any(t => !t.Info.IsStreetTile && !t.Info.IsPart && Contains(t.Cells, cells))))
                return ("The selection would overlap a bridge.", null);
            if (!replaceCovered && !covered.Contains(p) && info?.IsStreetTile != true)
                turnBlocker ??= p;
        }

        var clash = standing.Where(s => s.Tile == true && !covered.Contains(s.Prefab))
            .SelectMany(s => s.Targets.Where(i => loose[i].Info.IsStreetTile && Overlaps(loose[i].Cells, s.KnownCells))
                .Select(i => (Target: i, s.Prefab))).OrderBy(t => t.Target).FirstOrDefault().Prefab;
        if (clash is not null) return ($"The selection would partly overlap {clash.Name}.", null);
        if (turnBlocker is not null)
            return ($"The selection would turn onto {turnBlocker.Name}.", null);

        var removed = new HashSet<PrefabInstance>(covered);
        removed.UnionWith(PlacedGroupSites.CaptureRiders(_world, _library, _world.Prefabs, covered).Keys);
        removed.ExceptWith(moving);
        if (removed.Any(_isBridgePiece))
            return ("The selection would replace part of a bridge.", null);

        var leaving = moving.Concat(removed).ToHashSet();
        var restoring = paste ? wholeGroups : wholeGroups.Concat(landings.Select(l => l.Group)).ToHashSet();
        var turning = turnInPlace ? landings.Where(StaysPut).Select(l => l.Group).ToHashSet() : [];
        var edit = GroupGroundEdit.Find(_world, _library, restoring, leaving,
            landings.Select(l => (l.Site, BlendOf(l, turning))), bridges: _bridges, covered: removed);
        var placer = new PoiGroupPlacer(_world, _library, bridges: _bridges, tunnels: _tunnels);
        var levels = new Dictionary<PlacedPoiGroup, PoiGroupPlan>();
        foreach (var landing in landings)
        {
            bool stays = turning.Contains(landing.Group);
            var level = placer.AtGround(landing.Plan, landing.Site, landing.Group.Ground,
                targets.Where(t => GroupOf(t.Prefab) == landing.Group).Select(t => t.Prefab.Position.Y),
                stays ? null : RestoredGround(edit, placer), keepGround: stays ? landing.Group.Ground : null);
            if (level.Blocked is { } heightProblem) return (heightProblem, null);
            levels.Add(landing.Group, level);
        }
        return (null, new Drop(spawns, targets, loose, landings, covered, removed, wholeGroups, restoring, turning, leaving, edit, levels));
    }

    /// <summary>The ground without the groups in <paramref name="edit"/>. It is the same for every place that lifts the same groups.</summary>
    private GroupGroundEdit.GroundPreview? RestoredGround(GroupGroundEdit edit, PoiGroupPlacer placer)
    {
        var groups = edit.Entries.Select(e => e.Group).ToArray();
        if (_restored is { } last && last.Groups.SequenceEqual(groups)) return last.Ground;
        var records = edit.Records.Select(GroundRecord.BoundsOf).Aggregate(GridRect.Empty, (a, b) => a.Union(b));
        var ground = edit.Preview(records, placer.Layers(_wilderness));
        _restored = (groups, ground);
        return ground;
    }

    /// <param name="Cells">One cell when the library doesn't have the prefab. <paramref name="KnownCells"/> then has the size its group saved.</param>
    /// <param name="Tile">See <see cref="PrefabPlacer.KindOf"/>.</param>
    /// <param name="Targets">The indices of the landing prefabs it touches.</param>
    private sealed record StandingPrefab(PrefabInstance Prefab, PrefabInfo? Info, GridRect Cells, GridRect KnownCells, bool? Tile, List<int> Targets);

    /// <summary>The prefabs that the landing ones may cover or overlap, in the order of the world, found in one pass through it.</summary>
    private List<StandingPrefab> StandingUnder(Target[] landing, HashSet<PrefabInstance> moving)
    {
        var found = new List<StandingPrefab>();
        if (landing.Length == 0) return found;
        const int bucket = 64;
        var area = landing.Aggregate(GridRect.Empty, (bounds, t) => bounds.Union(t.Cells));
        var buckets = new Dictionary<(int X, int Z), List<int>>();
        for (int i = 0; i < landing.Length; i++)
        {
            var r = landing[i].Cells;
            for (int z = r.Z0 / bucket; z <= r.Z1 / bucket; z++)
                for (int x = r.X0 / bucket; x <= r.X1 / bucket; x++)
                {
                    if (!buckets.TryGetValue((x, z), out var list)) buckets[(x, z)] = list = [];
                    list.Add(i);
                }
        }

        foreach (var p in _world.Prefabs)
        {
            // A prefab can stand on the ground over a tunnel.
            if (TunnelPrefabs.IsPiece(p.Name)) continue;
            var info = _library.Find(p.Name);
            var cells = PrefabPlacer.Footprint(_world, p, _library);
            var known = info is null ? PlacedGroupSites.Footprint(_world, p, _library) : cells;
            var near = new GridRect(Math.Max(known.X0, area.X0), Math.Max(known.Z0, area.Z0),
                Math.Min(known.X1, area.X1), Math.Min(known.Z1, area.Z1));
            if (near.X0 > near.X1 || near.Z0 > near.Z1 || moving.Contains(p)) continue;
            List<int>? touched = null;
            for (int z = near.Z0 / bucket; z <= near.Z1 / bucket; z++)
                for (int x = near.X0 / bucket; x <= near.X1 / bucket; x++)
                    if (buckets.TryGetValue((x, z), out var list))
                        foreach (int i in list)
                        {
                            var r = landing[i].Cells;
                            if (r.X0 <= known.X1 && r.X1 >= known.X0 && r.Z0 <= known.Z1 && r.Z1 >= known.Z0 && touched?.Contains(i) != true)
                                (touched ??= []).Add(i);
                        }
            if (touched is not null) found.Add(new(p, info, cells, known, PrefabPlacer.KindOf(p, info), touched));
        }
        return found;
    }

    private string? Land(int dx, int dz, int steps, bool flatten, bool replaceCovered, EditSession session, int snap,
        List<PrefabInstance>? pastedPrefabs, List<SpawnPoint>? pastedSpawns)
    {
        ReplacedCount = 0;
        ForgetPreview();
        bool paste = pastedPrefabs is not null;
        var (problem, drop) = Check(Layout(dx, dz, steps, snap), dx, dz, steps, flatten, replaceCovered, paste);
        if (drop is null) return problem;
        var (spawns, targets, loose, landings, covered, removed, wholeGroups, restoring, turning, leaving, edit, levels) = drop;
        var moving = paste ? [] : _prefabs;
        double half = _world.Size / 2;
        var ignore = new HashSet<PrefabInstance>(moving);
        ignore.UnionWith(covered);

        var roots = loose.Where(t => !_riders.ContainsKey(t.Prefab)).OrderBy(t => t.Info.IsStreetTile).ToArray();
        var looseOffsets = roots.ToDictionary(t => t.Prefab, t => HeightOffset(t.Prefab, t.Info));
        var placer = new PoiGroupPlacer(_world, _library, bridges: _bridges, tunnels: _tunnels);
        edit.Lift(session, placer.Layers(_wilderness));
        edit.LevelAgain(session, restoring, extraProtected: landings.SelectMany(l => l.Site.Areas));
        long order = GroupGroundEdit.NextOrder(_world);
        var identities = new Dictionary<PlacedPoiGroup, PlacedPoiGroup>();
        foreach (var landing in landings)
        {
            var level = levels[landing.Group].Ground;
            int blend = BlendOf(landing, turning);
            var record = placer.Level(landing.Site, level, leaving, session, extraProtected: landings
                .Where(other => other != landing).SelectMany(other => other.Site.Areas),
                blend: blend, sparedRoads: turning.Contains(landing.Group) ? edit.SparedRoads(landing.Group) : null);
            var identity = landing.Group with
            {
                Id = paste ? Guid.NewGuid() : landing.Group.Id,
                Ground = level,
                GroundRecord = record,
                Order = order,
                Blend = blend,
                // A copy is the user's own, so taking down the towns leaves it.
                Stage = paste ? null : landing.Group.Stage is { } stage ? stage with { Turn = stage.Turn + steps & 3 } : null,
                Facts = PlacedGroupSites.Facts(targets.Where(t => t.Prefab.Group == landing.Group).Select(t => t.Info)),
                EmptiedAreas = landing.EmptiedAreas,
            };
            identities.Add(landing.Group, identity);
            PlacedGroupSites.Remember(identity, landing.Site);
            order++;
        }

        var tiles = roots.Where(t => t.Info.IsStreetTile).ToArray();
        int? tileGround = tiles.Select(t => PrefabPlacer.NeighbourTileGround(
                _world, _library, t.Info, t.Spot.X, t.Spot.Z, t.Spot.Rotation, ignore)).FirstOrDefault(h => h.HasValue)
            ?? tiles.Select(t => PrefabPlacer.RoadGround(_world, t.Cells)).FirstOrDefault(h => h.HasValue);
        if (tileGround is null && tiles.Length > 0)
        {
            var heights = tiles.Select(t => PrefabPlacer.MedianGround(_world, t.Cells)).Order().ToArray();
            tileGround = (heights[(heights.Length - 1) / 2] + heights[heights.Length / 2]) / 2;
        }

        var ground = roots.ToDictionary(t => t.Prefab, t => t.Info.IsStreetTile ? tileGround!.Value : SurfaceGround(t.Info, t.Cells));
        var yDeltas = roots.ToDictionary(t => t.Prefab,
            t => PrefabPlacer.PrefabY(t.Info, ground[t.Prefab]) + looseOffsets[t.Prefab] - t.Prefab.Position.Y);
        if (_wilderness is not null && landings.Length > 0)
        {
            var replacedByGroups = landings.SelectMany(l => l.Plan.Replaced).DistinctBy(t => t.Key).ToDictionary();
            if (replacedByGroups.Count > 0)
            {
                var bounds = landings.Select(l => l.Site.Bounds).Concat(replacedByGroups.Values)
                    .Aggregate(GridRect.Empty, (r, next) => r.Union(next)).Clamp(_world.Size, _world.Size);
                WildernessStage.ForgetReplacedPrefabs(_world, _wilderness, replacedByGroups, bounds, session);
            }
        }

        var pastedTiles = new Dictionary<PrefabInstance, PrefabInstance>();
        if (targets.Length > 0)
        {
            TouchPrefabs(session, moving.Concat(removed), targets.Select(t => t.Cells));
            _world.Prefabs.RemoveAll(removed.Contains);
            foreach (var t in targets)
            {
                var root = _riders.GetValueOrDefault(t.Prefab, t.Prefab);
                var prefab = paste ? t.Prefab.CloneAsNew() : t.Prefab;
                int delta = GroupOf(t.Prefab) is { } group ? checked((int)levels[group].Delta) : yDeltas[root];
                prefab.Position = t.Spot.Position with { Y = prefab.Position.Y + delta };
                prefab.Rotation = t.Spot.Rotation;
                pastedPrefabs?.Add(prefab);
                if (paste && t.Info.IsStreetTile) pastedTiles.Add(t.Prefab, prefab);
            }
            for (int i = 0; i < targets.Length; i++)
                if (targets[i].Prefab.Group is { } group)
                    (pastedPrefabs is null ? targets[i].Prefab : pastedPrefabs[i]).Group = identities[group];
            if (pastedPrefabs is not null) _world.Prefabs.AddRange(pastedPrefabs);
        }

        if (flatten)
        {
            var surfaces = roots.Where(t => !t.Info.IsPart).ToArray();
            var tunnelGround = PrefabPlacer.TunnelGround(_world, _library, _tunnels);
            foreach (var t in surfaces)
                PrefabPlacer.Flatten(_world, t.Cells, ground[t.Prefab],
                    t.Info.IsStreetTile ? PrefabPlacer.StreetTileBlend : PrefabPlacer.PoiBlend, session, true, _library,
                    pastedTiles.GetValueOrDefault(t.Prefab, t.Prefab), null, tunnels: tunnelGround);
            // Blends can reach into another POI. Restore the POI footprints, still sparing street tiles.
            if (surfaces.Length > 1)
                foreach (var t in surfaces.Where(t => !t.Info.IsStreetTile))
                    PrefabPlacer.Flatten(_world, t.Cells, ground[t.Prefab], 0, session, library: _library);
            // A loose part has no ground of its own: the levels and blends above can change the ground under it.
            for (int i = 0; i < targets.Length; i++)
            {
                var t = targets[i];
                if (!t.Info.IsPart || !looseOffsets.TryGetValue(t.Prefab, out int offset)) continue;
                var prefab = pastedPrefabs is null ? t.Prefab : pastedPrefabs[i];
                prefab.Position = prefab.Position with { Y = PrefabPlacer.PrefabY(t.Info, SurfaceGround(t.Info, t.Cells)) + offset };
            }
        }

        foreach (var (spawn, x, z, rotation) in spawns)
        {
            float wx = (float)x, wz = (float)z;
            int gx = (int)Math.Floor(x + half), gz = (int)Math.Floor(z + half);
            if (pastedSpawns is not null)
            {
                var added = SpawnHelper.Add(_world, gx, gz, rotation, session);
                added.X = wx;
                added.Z = wz;
                added.Y += _spawnHeightOffsets![spawn];
                pastedSpawns.Add(added);
                continue;
            }
            if (spawn.X != wx || spawn.Z != wz)
            {
                SpawnHelper.Move(_world, spawn, gx, gz, session);
                spawn.X = wx;
                spawn.Z = wz;
            }
            if (spawn.RotationY != rotation)
                SpawnHelper.Rotate(_world, spawn, rotation - spawn.RotationY, session);
        }
        ReplacedCount = removed.Count;
        return null;
    }

    /// <summary>Raises or lowers the selected prefabs and their riders. Returns a status message for the edit.</summary>
    public string? NudgeHeight(int blocks, EditSession session)
    {
        if (MovementProblem() is { } problem) return problem;
        if (blocks == 0) return null;
        if (_selectedPrefabs.Length == 0)
            return _spawns.Length == 0 ? null : "Spawn points can't be raised or lowered. Select a prefab.";

        var groups = _prefabs.Where(p => p.Group is not null).GroupBy(p => p.Group!).ToArray();
        if (groups.Length > 0 && (_prefabs.Any(p => GroupOf(p) is not null && (long)p.Position.Y + blocks is < 2 or > int.MaxValue) ||
            groups.Any(g => (long)g.Key.Ground + blocks is < 0 or > 255)))
            return "The group would be outside the height range.";
        TouchPrefabs(session, _prefabs, []);
        if (groups.Length > 0)
        {
            var heights = groups.ToDictionary(g => g.Key, g => g.Key.Ground + blocks);
            var edit = GroupGroundEdit.Find(_world, _library, heights.Keys.ToHashSet(), bridges: _bridges);
            edit.Lift(session, new PoiGroupPlacer(_world, _library, bridges: _bridges, tunnels: _tunnels).Layers(_wilderness));
            edit.LevelAgain(session, heights: heights);
        }
        foreach (var p in _prefabs) p.Position = p.Position with { Y = p.Position.Y + blocks };
        int low = _selectedPrefabs.Min(p => p.Position.Y), high = _selectedPrefabs.Max(p => p.Position.Y);
        string height = low == high ? $"y {low}" : $"y {low} to {high}";
        if (groups.Length == 1 && groups[0].Count() == _selectedPrefabs.Length) return $"{groups[0].Key.Name} is now at {height}.";
        return _selectedPrefabs.Length == 1
            ? $"{_selectedPrefabs[0].Name} is now at {height}."
            : $"{_selectedPrefabs.Length} prefabs are now at {height}.";
    }

    /// <summary>Turns the placed groups in the selection into normal prefabs.</summary>
    public void Ungroup(EditSession session)
    {
        foreach (var group in _prefabs.Select(p => p.Group).OfType<PlacedPoiGroup>().Distinct().ToArray())
            PlacedGroupSites.Ungroup(_world, _library, group, session, _bridges, _wilderness, _tunnels);
    }

    /// <summary>Removes the selected prefabs, their riders and the selected spawn points.</summary>
    public string? Delete(EditSession session) => Delete(session, null);

    /// <param name="region">What a stage leaves as it is: its groups are not lifted for this.</param>
    internal string? Delete(EditSession session, KeptRegion? region)
    {
        if (!_prefabs.IsSubsetOf(_world.Prefabs) || _spawns.Any(spawn => !_world.Spawns.Contains(spawn)))
            throw new ArgumentException("The selection contains a prefab or spawn point that isn't in the world.");
        if (_prefabs.Any(_isBridgePiece)) return "The selection contains part of a bridge.";
        if (_prefabs.Count > 0)
        {
            TouchPrefabs(session, _prefabs, []);
            var removed = _prefabs.Select(p => p.Group).OfType<PlacedPoiGroup>().ToHashSet();
            var edit = GroupGroundEdit.Find(_world, _library, removed, _prefabs, bridges: _bridges, region: region);
            edit.Lift(session, new PoiGroupPlacer(_world, _library, bridges: _bridges, tunnels: _tunnels).Layers(_wilderness));
            _world.Prefabs.RemoveAll(_prefabs.Contains);
            edit.LevelAgain(session, removed);
        }
        foreach (var spawn in _spawns) SpawnHelper.Delete(_world, spawn, session);
        return null;
    }

    private static bool Overlaps(GridRect a, GridRect b) =>
        a.X0 < b.X1 && a.X1 > b.X0 && a.Z0 < b.Z1 && a.Z1 > b.Z0;

    private static bool Contains(GridRect box, GridRect item) =>
        box.X0 <= item.X0 && box.X1 >= item.X1 && box.Z0 <= item.Z0 && box.Z1 >= item.Z1;

    /// <summary>The ground a prefab lands on, as a copy measures it: the road beside it, else the median ground.</summary>
    internal int SurfaceGround(PrefabInfo info, GridRect cells) =>
        (info.IsPart ? null : PrefabPlacer.RoadGround(_world, cells)) ?? PrefabPlacer.MedianGround(_world, cells);

    /// <summary>
    /// How far a root stands above or below its ground: the clipboard's offset for a paste, or, for a move, the
    /// offset at its place before the move. Street tiles in a move stay level with each other.
    /// </summary>
    internal int HeightOffset(PrefabInstance prefab, PrefabInfo info)
    {
        if (_prefabHeightOffsets is not null) return _prefabHeightOffsets.GetValueOrDefault(prefab);
        if (info.IsStreetTile) return 0;
        return PrefabPlacer.GroundUnder(info, GroundLevel.ForComparison(prefab, _library).Y) -
               SurfaceGround(info, PrefabPlacer.Footprint(_world, prefab, _library));
    }

    private string? MovementProblem()
    {
        if (_prefabs.Any(_isBridgePiece)) return "The selection contains part of a bridge.";
        var unknown = _prefabs.FirstOrDefault(p => _library.Find(p.Name) is null);
        return unknown is null ? null : $"{unknown.Name} is missing from the game folder's prefabs.";
    }

    private void TouchPrefabs(EditSession session, IEnumerable<PrefabInstance> before, IEnumerable<GridRect> after)
    {
        var cells = before.Select(p => PlacedGroupSites.Footprint(_world, p, _library)).Concat(after)
            .Aggregate(GridRect.Empty, (bounds, r) => bounds.Union(r));
        session.TouchList(_world.Prefabs, p => p.Clone(), cells.Clamp(_world.Size, _world.Size));
    }
}
