using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Generate;

/// <summary>
/// The level ground of loose POIs and street tiles that stay when what they stand on is taken down, such as a POI of a town's
/// outskirts that was turned (#951). Pass it to every <see cref="GroundRecord.Restore"/> of the take-down, then call
/// <see cref="Level"/>: the ground under each of them stays, and the ground around slopes to what came back.
/// </summary>
internal sealed class KeptGround
{
    private const int Block = GroundRecord.Block;

    /// <summary>Metres of slope for each metre between the level ground and the ground that comes back, as for features.</summary>
    private const int SlopeRun = 4;

    /// <summary>The widest slope, in metres.</summary>
    private const int WidestSlope = PrefabPlacer.StreetTileBlend;

    /// <summary>How far a height can be off after two blends, in height steps of 1/256 m.</summary>
    private const int Rounding = 4;

    /// <summary>One in this many recorded cells of a prefab's blend must have changed later, if it has none under it.</summary>
    private const int BlendShare = 4;

    /// <summary>One in this many recorded cells under a prefab must be at its level: the blend of a neighbour can change the others.</summary>
    private const int LevelShare = 5;

    private struct Cell
    {
        /// <summary>The height before the take-down, the one the newest record left, and the one all the records together put back.</summary>
        public ushort Was, After, Before;
        /// <summary>Whether a record changed it, whether a record left it as it is, and whether something else decides its height.</summary>
        public bool Recorded, Stood, Fixed;
        /// <summary>Whether a road went from it, whether the blend of a prefab that stays changed it later, and whether it has its new height.</summary>
        public bool RoadGone, Own, Done;
        /// <summary>Whether the slope that an earlier take-down made beside a prefab moved here.</summary>
        public bool Sloped;
        /// <summary>Whether it keeps the height the records left, for a road or a record that stays.</summary>
        public bool Apart;
        /// <summary>The share of the change that is held back: 1 at ground that stays, 0 past the slope.</summary>
        public float Held;
    }

    private readonly World _world;
    /// <summary>The Keep areas with what stands in them: nothing there changes.</summary>
    private readonly KeptRegion? _region;
    private readonly int _across;
    /// <summary>The street tiles, also those that go: the ground under them stays level.</summary>
    private readonly PrefabPlacer.StreetTileIndex _tiles;
    private readonly List<(PrefabInstance Prefab, GridRect Footprint, int Blend)> _standing = [];
    /// <summary>The prefabs with a slope beside them from an earlier take-down.</summary>
    private readonly IReadOnlySet<PrefabInstance> _sloped;
    /// <summary>
    /// The records of what stays, or null. With them, only ground that a removed record put back moves, or that a prefab's own blend
    /// laid on it. Roads that stay and ground shaped by hand keep their height, also where that leaves a step (#975). A prefab with a
    /// slope from an earlier take-down is the exception: its slope is made again whole.
    /// </summary>
    private readonly IReadOnlyList<byte[]>? _others;
    /// <summary>The blocks near a standing prefab, with their cells once a record changes one.</summary>
    private readonly Dictionary<int, Cell[]?> _blocks = [];
    private readonly List<(int X, int Z, byte Dry, byte Level)> _water = [];

    /// <summary>The cells that <see cref="Level"/> moved after the last record, with their height before that.</summary>
    internal Dictionary<(int X, int Z), ushort> Moved { get; } = [];
    /// <summary>The prefabs that have their level ground on what came down, once <see cref="Level"/> is done.</summary>
    internal List<(PrefabInstance Prefab, GridRect Footprint)> Staying { get; } = [];

    private KeptGround(World world, PrefabLibrary library, KeptRegion? region, IReadOnlySet<PrefabInstance> sloped, IReadOnlyList<byte[]>? others)
    {
        _sloped = sloped;
        _others = others;
        _world = world;
        _region = region;
        _tiles = new(world, library);
        _across = (world.Size + Block - 1) / Block;
    }

    /// <summary>
    /// Null when no prefab that can stay is near the <paramref name="records"/> that come down. Call it while everything still
    /// stands: <paramref name="leaving"/> has the prefabs that go in the same edit. Parts and bridge sections have no level ground of
    /// their own, the size of a prefab the library doesn't have isn't known, and what stands on a placed group follows the group.
    /// </summary>
    /// <param name="sloped">The prefabs with a slope beside them from an earlier take-down (<see cref="StandingGround.WithSlopes"/>).</param>
    /// <param name="others">The records of what stays, for a highway or bridge: only the ground of the records that go moves then.</param>
    internal static KeptGround? Find(World world, PrefabLibrary library, IEnumerable<byte[]> records, IReadOnlySet<PrefabInstance> leaving,
        KeptRegion? region = null, IReadOnlySet<PrefabInstance>? sloped = null, IEnumerable<byte[]>? others = null)
    {
        var loose = world.Prefabs.Where(p => p.Group is null && !leaving.Contains(p)).ToList();
        if (loose.Count == 0) return null;
        GridRect[] reach = [.. records.Select(GroundRecord.BoundsOf).Where(r => !r.IsEmpty)];
        HashSet<PrefabInstance>? riders = null;
        KeptGround? kept = null;
        foreach (var prefab in loose)
        {
            if (library.Find(prefab.Name) is not { IsPart: false, IsBridgeSection: false } info) continue;
            var footprint = PrefabPlacer.Footprint(world, prefab, library).Clamp(world.Size, world.Size);
            if (footprint.IsEmpty || region?.Overlaps(footprint) == true) continue;
            int blend = info.IsStreetTile ? PrefabPlacer.StreetTileBlend : PrefabPlacer.PoiBlend;
            // A slope is longer than the blend.
            var blended = Around(footprint, sloped?.Contains(prefab) == true ? WidestSlope : blend);
            if (!reach.Any(r => GroupGroundEdit.Overlaps(r, blended))) continue;
            riders ??= [.. PlacedGroupSites.Riders(world, library)];
            if (riders.Contains(prefab)) continue;
            kept ??= new(world, library, region, sloped ?? new HashSet<PrefabInstance>(), others is null ? null : [.. others]);
            kept._standing.Add((prefab, footprint, blend));
            foreach (int block in kept.BlocksOf(kept.SlopeOf(footprint))) kept._blocks.TryAdd(block, null);
        }
        if (kept is null) return null;
        // A POI on a street tile stands on the tile's ground.
        var tiles = kept._standing.Where(s => s.Blend == PrefabPlacer.StreetTileBlend).Select(s => s.Footprint).ToList();
        kept._standing.RemoveAll(s => s.Blend != PrefabPlacer.StreetTileBlend && tiles.Any(t => t.X0 <= s.Footprint.X0 && t.Z0 <= s.Footprint.Z0
            && t.X1 >= s.Footprint.X1 && t.Z1 >= s.Footprint.Z1));
        return kept;
    }

    /// <summary>
    /// A record that changed a cell from height <paramref name="before"/> to <paramref name="after"/> puts it back from
    /// <paramref name="now"/>, or leaves it if it <paramref name="stays"/>, as something changed it later.
    /// </summary>
    internal void Add(int x, int z, ushort now, int before, int after, bool stays)
    {
        if (CellsAt(x, z) is not { } cells) return;
        ref var cell = ref cells[IndexOf(x, z)];
        if (!cell.Recorded) (cell.Was, cell.After) = (now, (ushort)after);
        // Records come newest first, so an older one goes on from what the newer one found.
        cell.Before = (ushort)Math.Clamp(cell.Recorded ? cell.Before + before - after : before, 0, ushort.MaxValue);
        cell.Recorded = true;
        cell.Stood |= stays;
    }

    /// <summary>Something else decides the height of this cell, such as a bridge or a placed group.</summary>
    internal void Fix(int x, int z, ushort now, bool stays)
    {
        Add(x, z, now, now, now, stays);
        if (CellsAt(x, z) is { } cells) cells[IndexOf(x, z)].Fixed = true;
    }

    /// <summary>The slope beside a prefab went up or down with the ground here.</summary>
    internal void AddSlope(int x, int z)
    {
        if (CellsAt(x, z) is { } cells) cells[IndexOf(x, z)].Sloped = true;
    }

    /// <summary>A record took a road off this cell.</summary>
    internal void RemoveRoad(int x, int z)
    {
        if (CellsAt(x, z) is { } cells) cells[IndexOf(x, z)].RoadGone = true;
    }

    /// <summary>A record put water back on a cell that was <paramref name="dry"/> since.</summary>
    internal void AddWater(int x, int z, byte dry, byte level)
    {
        if (_blocks.ContainsKey(BlockOf(x, z))) _water.Add((x, z, dry, level));
    }

    /// <summary>
    /// Gives the prefabs that stay their level ground again, after every record is put back. Around each one, the cells that came
    /// back and those that its own blend changed after the record get a share of the change. Ground that something else changed
    /// later (a road, another town) stays as the records left it, and the slope meets it.
    /// </summary>
    internal void Level(EditSession session)
    {
        var staying = new List<(GridRect Footprint, int Width, bool Again, bool Careful)>();
        var blended = new Dictionary<int, float>();
        foreach (var (prefab, footprint, blend) in _standing)
        {
            ushort level = LevelUnder(footprint);
            if (!Stays(footprint, blend, level, _sloped.Contains(prefab), out int change, out bool again) || !FindOwnBlend(prefab, footprint, blend, level, blended)) continue;
            Staying.Add((prefab, footprint));
            staying.Add((footprint, Math.Clamp((int)MathF.Ceiling(World.HeightToMetres((ushort)change) * SlopeRun), blend, WidestSlope), again, IsCareful(prefab)));
        }
        if (staying.Count == 0) return;
        HoldOthers([.. staying.Where(s => s.Careful).Select(s => SlopeOf(s.Footprint))]);

        foreach (var (footprint, width, again, careful) in staying)
        {
            var area = SlopeOf(footprint);
            var (built, back) = Edges(footprint, again, careful);
            var toBuilt = NearestCells.Find(area, built);
            var toBack = NearestCells.Find(area, back);
            ForEach(area, (int x, int z, ref Cell cell) =>
            {
                if (careful && cell.Apart) return;
                float distance = Distance(footprint, x, z);
                float held = Math.Max(1 - Ease(distance / width), 1 - (toBuilt?.Fraction(x, z, width) ?? 1));
                // Right beside the prefab its own ground comes first.
                if (toBack is not null && distance > 0) held *= toBack.Fraction(x, z, Math.Min(width, (int)MathF.Ceiling(distance)));
                cell.Held = Math.Max(cell.Held, held);
            });
            if (NearestCells.Find(area, [.. built, .. back]) is not { } edges) continue;
            foreach (int key in blended.Keys.ToList())
            {
                int x = key % _world.Size, z = key / _world.Size;
                if (!area.Contains(x, z)) continue;
                float was = CellAt(x, z) is { Recorded: true } cell ? cell.Was : _world.Height[x, z];
                blended[key] = was + (blended[key] - was) * edges.Fraction(x, z, PrefabPlacer.RoadClearance);
            }
        }

        foreach (var (footprint, _, _, _) in staying)
        {
            var slope = SlopeOf(footprint);
            session.Touch(_world.Height, slope);
            ForEach(slope, (int x, int z, ref Cell cell) =>
            {
                // Slopes can overlap.
                if (cell.Held == 0 || cell.Fixed || cell.Done || _region?.Contains(x, z) == true) return;
                cell.Done = true;
                ushort height = _world.Height[x, z];
                int change = ChangeOf(x, z, cell);
                float from = blended.Remove(x + z * _world.Size, out float level) ? level : cell.Recorded ? cell.Was : height;
                var to = (ushort)Math.Clamp((int)MathF.Round(from + change * (1 - cell.Held)), 0, ushort.MaxValue);
                // Right beside the prefab its blend is level, as a yard made by hand is.
                if (_others is null || !cell.Own || Math.Abs(to - height) > Rounding) Set(x, z, to);
            });
        }
        // Cells beside a road that is gone, which no record changed.
        foreach (var (key, height) in blended)
        {
            int x = key % _world.Size, z = key / _world.Size;
            var cell = CellAt(x, z);
            if (cell.Apart || _others is not null && cell.Recorded || _region?.Contains(x, z) == true) continue;
            session.Touch(_world.Height, new GridRect(x, z, x + 1, z + 1));
            Set(x, z, (ushort)MathF.Round(height));
        }
        // Ground held above the water stays dry.
        if (_world.Water is not { } water) return;
        foreach (var (x, z, dry, level) in _water)
        {
            if (_blocks[BlockOf(x, z)] is not { } cells || cells[IndexOf(x, z)] is not { Held: > 0, Fixed: false }) continue;
            if (water[x, z] != level || World.HeightToMetres(_world.Height[x, z]) - 0.5f <= level) continue;
            session.Touch(water, new GridRect(x, z, x + 1, z + 1));
            water[x, z] = dry;
        }

        void Set(int x, int z, ushort height)
        {
            ref ushort now = ref _world.Height.Row(z)[x];
            if (now == height) return;
            Moved.TryAdd((x, z), now);
            now = height;
        }
    }

    private bool IsCareful(PrefabInstance prefab) => _others is not null && !_sloped.Contains(prefab);

    /// <summary>
    /// Marks the cells that keep the height the records left: a road that stays, and what another record has to find as it left it,
    /// or a highway under a bridge would leave its bank and paint behind when it goes later.
    /// </summary>
    private void HoldOthers(GridRect[] slopes)
    {
        foreach (var slope in slopes)
            ForEach(slope, (int x, int z, ref Cell cell) => cell.Apart = _world.Roads is { } roads && RoadPaint.IsRoad(roads[x, z]));
        foreach (var run in (_others ?? []).Where(r => slopes.Any(s => GroupGroundEdit.Overlaps(GroundRecord.BoundsOf(r), s))).SelectMany(GroundRecord.ReadRuns))
            for (int i = 0; run.Kind is 1 or 3 or 4 && i < run.Count; i++)
                if ((run.Kind != 4 || _world.Height[run.X0 + i, run.Z] == run.Values[2 * i + 1]) && _blocks.GetValueOrDefault(BlockOf(run.X0 + i, run.Z)) is { } cells)
                    cells[IndexOf(run.X0 + i, run.Z)].Apart = true;
    }

    /// <summary>
    /// The level of the ground under a prefab before the take-down: its most common height. The prefab itself can stand higher
    /// or lower, as Page Up and Page Down don't move the ground.
    /// </summary>
    private ushort LevelUnder(GridRect footprint)
    {
        var heights = new Dictionary<ushort, int>();
        for (int z = footprint.Z0; z < footprint.Z1; z++)
            for (int x = footprint.X0; x < footprint.X1; x++)
            {
                ushort height = CellAt(x, z) is { Recorded: true } cell ? cell.Was : _world.Height[x, z];
                heights[height] = heights.GetValueOrDefault(height) + 1;
            }
        return heights.MaxBy(h => h.Value).Key;
    }

    /// <summary>
    /// Whether a prefab has level ground on what the records changed: enough of the cells they changed under it are at its level.
    /// Where only the blend of a prefab lies on them, it must have been levelled after they were made, as the records put back
    /// the ground around an older one as it was. <paramref name="change"/> is the most they put back under and beside it.
    /// A slope beside it (<paramref name="sloped"/>) that moved was made because it has level ground there, and is made <paramref name="again"/>.
    /// </summary>
    private bool Stays(GridRect footprint, int blend, ushort level, bool sloped, out int change, out bool again)
    {
        int under = 0, levelled = 0, beside = 0, later = 0, most = 0;
        bool moved = false;
        ForEach(Around(footprint, sloped ? WidestSlope : blend), (int x, int z, ref Cell cell) =>
        {
            float distance = Distance(footprint, x, z);
            if (!cell.Recorded || cell.Fixed) return;
            if (sloped && cell.Sloped && distance < WidestSlope)
            {
                moved = true;
                most = Math.Max(most, Math.Abs(cell.Before - cell.After));
            }
            if (distance >= blend) return;
            most = Math.Max(most, Math.Abs(cell.Before - cell.After));
            if (distance == 0)
            {
                under++;
                if (cell.Was == level) levelled++;
                return;
            }
            beside++;
            if (Stood(x, z, cell) && !(_world.Roads is { } roads && RoadPaint.IsRoad(roads[x, z]))) later++;
        });
        (change, again) = (most, moved);
        return moved || (under > 0 ? levelled * LevelShare >= under : later > 0 && later * BlendShare >= beside);
    }

    /// <summary>
    /// Marks the cells that the prefab's own blend changed after the records, by the height it gives them. Where a road is gone
    /// that the blend had left at its own height, a trench or a bank up to the prefab would stay: there the blend goes over it,
    /// as if the prefab was placed with no road there. The new heights go in <paramref name="blended"/>, by cell
    /// (x + z * the world's size). False for a street tile whose ground is part of a town's.
    /// </summary>
    private bool FindOwnBlend(PrefabInstance prefab, GridRect footprint, int blend, ushort level, Dictionary<int, float> blended)
    {
        const int clearance = PrefabPlacer.RoadClearance;
        bool careful = IsCareful(prefab);
        var area = Around(footprint, blend).Clamp(_world.Size, _world.Size);
        int width = area.X1 - area.X0;
        float[]? gone = null;
        ForEach(Around(area, clearance), (int x, int z, ref Cell cell) =>
        {
            if (!cell.RoadGone) return;
            if (gone is null) Array.Fill(gone = new float[width * (area.Z1 - area.Z0)], float.MaxValue);
            for (int nz = Math.Max(area.Z0, z - clearance); nz < Math.Min(area.Z1, z + clearance + 1); nz++)
                for (int nx = Math.Max(area.X0, x - clearance); nx < Math.Min(area.X1, x + clearance + 1); nx++)
                {
                    ref float distance = ref gone[(nz - area.Z0) * width + nx - area.X0];
                    distance = Math.Min(distance, MathF.Sqrt((nx - x) * (nx - x) + (nz - z) * (nz - z)));
                }
        });
        // A street can keep its paint under the prefab. It ends there now, so it no longer stops the blend.
        var painted = PrefabPlacer.RoadDistance(_world, area, clearance);
        var roads = PrefabPlacer.RoadDistance(_world, area, clearance, (x, z) => !footprint.Contains(x, z));
        var tiles = _tiles.DistanceTo(area, prefab);
        // The share of the old ground in the blend, with the roads that are left and with those that were there.
        (float Now, float Before) Fractions(int x, int z)
        {
            int i = (z - area.Z0) * width + x - area.X0;
            float t = Distance(footprint, x, z) / blend;
            if (t >= 1) return (1, 1);
            float clear = Math.Min(roads?[i] ?? float.MaxValue, tiles?[i] ?? float.MaxValue) / clearance;
            float clearBefore = Math.Min(clear, Math.Min(gone?[i] ?? float.MaxValue, painted?[i] ?? float.MaxValue) / clearance);
            return (PrefabPlacer.BlendFraction(t, clear, true), PrefabPlacer.BlendFraction(t, clearBefore, true));
        }

        int own = 0, other = 0;
        var changed = new List<(int X, int Z)>();
        ForEach(area, (int x, int z, ref Cell cell) =>
        {
            if (!Stood(x, z, cell) || cell.Fixed || footprint.Contains(x, z) || Distance(footprint, x, z) >= blend) return;
            // A prefab that was turned blended the ground twice.
            float before = Fractions(x, z).Before, once = level + (cell.After - level) * before, twice = level + (once - level) * before;
            bool fits = cell.Was >= Math.Min(once, twice) - Rounding && cell.Was <= Math.Max(once, twice) + Rounding;
            // Ground shaped by hand can lie between the two, or a little beside them.
            if (careful && fits)
            {
                ushort Blended(ushort height) => World.MetresToHeight(World.HeightToMetres(height) * before + World.HeightToMetres(level) * (1 - before));
                ushort first = Blended(cell.After);
                fits = cell.Was == first || cell.Was == Blended(first);
            }
            if (fits) changed.Add((x, z));
            // Right beside the prefab or a road, or where the ground was level anyway, every blend looks the same.
            if (before is < 0.4f or > 0.75f || before > Ease(Distance(footprint, x, z) / blend) + 0.01f || Math.Abs(cell.After - level) < World.MetresToHeight(0.5f)) return;
            if (fits) own++;
            else other++;
        });
        // The tiles of a big town are levelled together, with a wider blend. That town stands as before, so its ground does too.
        if (own <= other && blend == PrefabPlacer.StreetTileBlend) return false;
        if (other > own) return true;
        // A cell shaped by hand can have the height of the blend by chance, but not the ones around it too.
        if (careful)
        {
            var fitting = changed.ToHashSet();
            changed.RemoveAll(c => new[] { (c.X + 1, c.Z), (c.X - 1, c.Z), (c.X, c.Z + 1), (c.X, c.Z - 1) }.Any(n =>
                !fitting.Contains(n) && !footprint.Contains(n.Item1, n.Item2) && Distance(footprint, n.Item1, n.Item2) < blend && Stood(n.Item1, n.Item2, CellAt(n.Item1, n.Item2))));
        }
        foreach (var (x, z) in changed) CellsAt(x, z)![IndexOf(x, z)].Own = true;

        if (gone is null) return true;
        var others = _standing.Where(s => GroupGroundEdit.Overlaps(s.Footprint, area)).Select(s => s.Footprint).ToArray();
        for (int z = area.Z0; z < area.Z1; z++)
            for (int x = area.X0; x < area.X1; x++)
            {
                if (gone[(z - area.Z0) * width + x - area.X0] >= clearance || others.Any(r => r.Contains(x, z))) continue;
                var (now, before) = Fractions(x, z);
                if (now >= before) continue;
                int key = x + z * _world.Size;
                var cell = CellAt(x, z);
                if (cell.Fixed || Stood(x, z, cell) && !cell.Own || careful && cell is { Recorded: false, RoadGone: false } && !IsWithin(x, z)) continue;
                if (!blended.TryGetValue(key, out float height)) height = cell.Recorded ? cell.Was : _world.Height[x, z];
                blended[key] = level + (height - level) * now / before;
            }
        return true;
    }

    /// <summary>Whether a record that is gone changed this cell by metres, and one beside it not at all.</summary>
    private bool IsWall(int x, int z, in Cell cell) => cell.Recorded && !Stood(x, z, cell) && Math.Abs(cell.Before - cell.After) > World.MetresToHeight(1)
        && !(CellAt(Math.Max(0, x - 1), z).Recorded && CellAt(Math.Min(_world.Size - 1, x + 1), z).Recorded
            && CellAt(x, Math.Max(0, z - 1)).Recorded && CellAt(x, Math.Min(_world.Size - 1, z + 1)).Recorded);

    /// <summary>Whether a cell that the road left at its height by chance is inside the ground that came back, and not beside it.</summary>
    private bool IsWithin(int x, int z) => new[] { (x + 1, z), (x - 1, z), (x, z + 1), (x, z - 1) }.Count(n => n.Item1 >= 0 && n.Item2 >= 0
        && n.Item1 < _world.Size && n.Item2 < _world.Size && CellAt(n.Item1, n.Item2) is { Recorded: true } c && (c.Own || !Stood(n.Item1, n.Item2, c))) >= 3;

    /// <summary>
    /// The edge cells of the ground near a prefab that stays because something else changed it later. Most of it was fitted to the
    /// ground as it was <em>built</em>, so the ground beside it must keep that height. Where the ground that comes <em>back</em>
    /// fits better (a road cut into the edge of a lot that is gone), the slope must give way to it. A slope that is made <paramref name="again"/> already
    /// fitted the ground beside the prefab, so it doesn't.
    /// </summary>
    private (List<(int X, int Z)> Built, List<(int X, int Z)> Back) Edges(GridRect footprint, bool again, bool careful)
    {
        List<(int X, int Z)> built = [], back = [];
        ForEach(Around(footprint, WidestSlope), (int x, int z, ref Cell cell) =>
        {
            // A ramp starts with a wall under the deck, which would show without the deck.
            bool apart = careful && (cell.Apart || IsWall(x, z, cell));
            if (!apart && (!Stood(x, z, cell) || cell.Own) || footprint.Contains(x, z) || Distance(footprint, x, z) >= WidestSlope) return;
            bool edge = false;
            int asBuilt = 0, asBack = 0;
            foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                int nx = x + dx, nz = z + dz;
                if (nx < 0 || nz < 0 || nx >= _world.Size || nz >= _world.Size || footprint.Contains(nx, nz)) continue;
                var beside = CellAt(nx, nz);
                if (careful && beside.Apart || Stood(nx, nz, beside) && !beside.Own) continue;
                edge = true;
                if (!beside.Recorded) continue;
                asBuilt += Math.Abs(beside.Was - cell.Was);
                asBack += Math.Abs(beside.Was + ChangeOf(nx, nz, beside) - cell.Was);
            }
            if (edge) (!apart && (again || asBuilt <= asBack) ? built : back).Add((x, z));
        });
        return (built, back);
    }

    /// <summary>What the records put back on a cell, or would have if the blend of a prefab that stays hadn't changed it.</summary>
    private int ChangeOf(int x, int z, in Cell cell) =>
        !cell.Recorded ? 0 : cell.Own ? cell.Before - cell.After : _world.Height[x, z] - cell.Was;

    private Cell CellAt(int x, int z) => _blocks.GetValueOrDefault(BlockOf(x, z)) is { } cells ? cells[IndexOf(x, z)] : default;

    private static float Ease(float t) => t >= 1 ? 1 : t * t * (3 - 2 * t);

    /// <summary>An older record can still have put back a cell that a newer one left.</summary>
    private bool Stood(int x, int z, in Cell cell) => cell.Stood && _world.Height[x, z] == cell.Was;

    /// <summary>Metres from the nearest cell of the footprint, 0 in it.</summary>
    private static float Distance(GridRect r, int x, int z)
    {
        int dx = Math.Max(0, Math.Max(r.X0 - x, x - r.X1 + 1)), dz = Math.Max(0, Math.Max(r.Z0 - z, z - r.Z1 + 1));
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    private delegate void CellAction(int x, int z, ref Cell cell);

    /// <summary>Visits the cells of <paramref name="area"/> that a record changed or took a road off.</summary>
    private void ForEach(GridRect area, CellAction visit)
    {
        area = area.Clamp(_world.Size, _world.Size);
        foreach (int block in BlocksOf(area))
        {
            if (_blocks.GetValueOrDefault(block) is not { } cells) continue;
            int x0 = block % _across * Block, z0 = block / _across * Block;
            for (int z = Math.Max(area.Z0, z0); z < Math.Min(area.Z1, z0 + Block); z++)
                for (int x = Math.Max(area.X0, x0); x < Math.Min(area.X1, x0 + Block); x++)
                {
                    ref var cell = ref cells[IndexOf(x, z)];
                    if (cell.Recorded || cell.RoadGone) visit(x, z, ref cell);
                }
        }
    }

    private Cell[]? CellsAt(int x, int z)
    {
        int block = BlockOf(x, z);
        if (!_blocks.TryGetValue(block, out var cells)) return null;
        return cells ?? (_blocks[block] = new Cell[Block * Block]);
    }

    /// <summary>Where ground can slope beside a prefab: round it, and round what else stays there.</summary>
    private GridRect SlopeOf(GridRect footprint) => Around(footprint, 2 * WidestSlope).Clamp(_world.Size, _world.Size);

    private static GridRect Around(GridRect r, int reach) => new(r.X0 - reach, r.Z0 - reach, r.X1 + reach, r.Z1 + reach);

    private IEnumerable<int> BlocksOf(GridRect area)
    {
        for (int z = area.Z0 / Block; z <= (area.Z1 - 1) / Block; z++)
            for (int x = area.X0 / Block; x <= (area.X1 - 1) / Block; x++) yield return x + z * _across;
    }

    private int BlockOf(int x, int z) => x / Block + z / Block * _across;
    private static int IndexOf(int x, int z) => x % Block + z % Block * Block;
}
