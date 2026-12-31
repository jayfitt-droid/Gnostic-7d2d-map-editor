using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Localization;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <summary>Where a prefab would go: its min corner in world coords (centre of the map is 0,0) and rotation.</summary>
public readonly record struct PrefabSpot(int X, int Y, int Z, int Rotation)
{
    public Int3 Position => new(X, Y, Z);
}

/// <summary>A street-tile lot a POI snaps into, with the spot RWG would give the POI there.</summary>
public sealed record LotSnap(PrefabInstance Tile, PrefabMarker Lot, int LotX, int LotZ, bool Fits, PrefabSpot Spot);

/// <summary>What replacing <paramref name="Old"/> with <paramref name="Info"/> would do (<see cref="PrefabPlacer.PlanReplace"/>).</summary>
/// <param name="Covered">The prefabs of its own kind that the new one covers, which go.</param>
/// <param name="Blocked">Why it can't be done, or null.</param>
public sealed record ReplacePlan(PrefabInstance Old, PrefabInfo Info, PrefabSpot Spot, LotSnap? Lot,
    IReadOnlyList<PrefabInstance> Covered, string? Blocked)
{
    /// <summary>What to warn about at the new spot, as <see cref="PrefabPlacer.Check"/> gives it. Empty when blocked.</summary>
    public IReadOnlyList<string> Warnings { get; internal init; } = [];

    /// <summary>The old prefab and its parts.</summary>
    internal IReadOnlySet<PrefabInstance> Leaving { get; init; } = new HashSet<PrefabInstance>();

    /// <summary>The old prefab's footprint in grid metres.</summary>
    internal GridRect OldCells { get; init; }

    /// <summary>What the status bar says once it is done.</summary>
    public string Done =>
        $"Replaced {Old.Name} with {Info.Name}"
        + (Covered.Count == 0 ? "" : $" and removed {ToolCardText.Count(Covered.Count, Info.IsStreetTile ? "street tile" : "POI")} it covers: "
            + string.Join(", ", Covered.Select(p => p.Name)))
        + (Warnings.Count > 0 ? ". Warning: " + string.Join(", ", Warnings) : ".");
}

/// <summary>
/// Places prefabs the way RWG does. A wilderness POI sits at the median ground height of its footprint
/// plus its YOffset, and the ground is set to that height under it and blended back over 18 m
/// (StreetTile.SmoothTerrainRect). RWG writes dtm.raw 1 m below its working heights, so in dtm.raw terms a
/// prefab's y is the ground + 1 + YOffset. Street tiles sit on a 150 m grid, share a town height and blend over 50 m.
/// On load the game copies each prefab's own terrain blocks into the heightmap, so the flattening only has
/// to make the surroundings meet the prefab.
/// </summary>
public static class PrefabPlacer
{
    public const int PoiBlend = 18;
    public const int StreetTileBlend = 50;
    public const int StreetTileSize = 150;

    /// <summary>RWG rejects wilderness spots whose ground differs from the centre by more than this.</summary>
    public const int MaxGroundVariation = 11;

    /// <summary>The y a prefab gets standing on dtm.raw ground of <paramref name="ground"/> metres.</summary>
    public static int PrefabY(PrefabInfo info, int ground) => ground + 1 + info.YOffset;

    /// <summary>The dtm.raw ground height a prefab at <paramref name="y"/> stands on.</summary>
    public static int GroundUnder(PrefabInfo info, int y) => y - 1 - info.YOffset;

    /// <summary>A footprint in grid cells (x east, z north from the south-west corner).</summary>
    public static GridRect Footprint(World world, PrefabInfo info, int x, int z, int rotation)
    {
        var (sx, sz) = info.Footprint(rotation);
        int gx = world.WorldToGrid(x), gz = world.WorldToGrid(z);
        return new GridRect(gx, gz, gx + sx, gz + sz);
    }

    public static GridRect Footprint(World world, PrefabInstance p, PrefabLibrary library)
    {
        var (sx, sz) = library.Find(p.Name)?.Footprint(p.Rotation) ?? (1, 1);
        int gx = world.WorldToGrid(p.Position.X), gz = world.WorldToGrid(p.Position.Z);
        return new GridRect(gx, gz, gx + sx, gz + sz);
    }

    /// <summary>The median of the rounded-up ground heights in <paramref name="cells"/>, as RWG computes it.</summary>
    public static int MedianGround(World world, GridRect cells)
    {
        cells = cells.Clamp(world.Size, world.Size);
        if (cells.IsEmpty) return 0;
        var heights = new List<int>((cells.X1 - cells.X0) * (cells.Z1 - cells.Z0));
        for (int z = cells.Z0; z < cells.Z1; z++)
            for (int x = cells.X0; x < cells.X1; x++)
                heights.Add((int)MathF.Ceiling(World.HeightToMetres(world.Height[x, z])));
        heights.Sort();
        int mid = heights.Count / 2;
        return heights.Count % 2 == 0 ? (heights[mid] + heights[mid - 1]) / 2 : heights[mid];
    }

    /// <summary>How far (in metres) from a road the blend around a flattened footprint fades in, so roads keep their shape.</summary>
    public const int RoadClearance = 6;

    /// <summary>How far from another street tile the blend fades in.</summary>
    private const int StreetTileClearance = 6;

    /// <summary>
    /// Sets the ground in <paramref name="cells"/> to <paramref name="height"/> metres and blends it back into
    /// the surrounding terrain with a smoothstep over <paramref name="blend"/> metres. Roads outside the cells are
    /// left as they are, the blend easing in over <see cref="RoadClearance"/> m beside them, unless
    /// <paramref name="spareRoads"/> is false (levelling a road to a prefab, #40). With a prefab library, other
    /// street tiles keep their ground and the blend eases in beside them. Returns the cells changed.
    /// </summary>
    /// <summary>Spatial index of street tiles for repeated terrain edits.</summary>
    public static string GroupBlocked(PlacedPoiGroup group) => $"Ungroup or delete {group.Name} first.";

    private static string? GroupedReason(PrefabInstance prefab) =>
        prefab.Group is { } group ? $"{prefab.Name} is part of a placed POI group. {GroupBlocked(group)}" : null;

    private static void RefuseGrouped(PrefabInstance prefab)
    {
        if (GroupedReason(prefab) is { } reason) throw new EditRefusedException(reason);
    }

    internal sealed class StreetTileIndex
    {
        private const int Bucket = 128;
        private readonly int _size, _across;
        private readonly List<(PrefabInstance? Prefab, GridRect Cells)>?[] _buckets;

        public StreetTileIndex(World world, PrefabLibrary library, IReadOnlyList<GridRect>? protectedAreas = null, bool protectGroups = true, bool protectTiles = true)
        {
            _size = world.Size;
            _across = (_size + Bucket - 1) / Bucket;
            _buckets = new List<(PrefabInstance?, GridRect)>?[_across * _across];
            foreach (var prefab in protectTiles ? world.Prefabs : [])
            {
                if (library.Find(prefab.Name) is not { IsStreetTile: true } info) continue;
                Add(prefab, Footprint(world, info, prefab.Position.X, prefab.Position.Z, prefab.Rotation).Clamp(_size, _size));
            }
            if (protectGroups)
                foreach (var area in PlacedGroupSites.Read(world, library).Areas) Add(null, area.Clamp(_size, _size));
            if (protectedAreas is not null)
                foreach (var area in protectedAreas)
                    Add(null, area.Clamp(_size, _size));
        }

        public void Add(PrefabInstance? prefab, GridRect cells)
        {
            if (cells.IsEmpty) return;
            int bz0 = cells.Z0 / Bucket, bz1 = (cells.Z1 - 1) / Bucket;
            int bx0 = cells.X0 / Bucket, bx1 = (cells.X1 - 1) / Bucket;
            for (int bz = bz0; bz <= bz1; bz++)
                for (int bx = bx0; bx <= bx1; bx++)
                    (_buckets[bx + bz * _across] ??= []).Add((prefab, cells));
        }

        public float[]? DistanceTo(GridRect area, PrefabInstance? ownTile, int reach = StreetTileClearance)
        {
            int width = area.X1 - area.X0;
            var search = new GridRect(area.X0 - reach, area.Z0 - reach, area.X1 + reach, area.Z1 + reach).Clamp(_size, _size);
            if (search.IsEmpty) return null;
            float[]? result = null;
            int bz0 = search.Z0 / Bucket, bz1 = (search.Z1 - 1) / Bucket;
            int bx0 = search.X0 / Bucket, bx1 = (search.X1 - 1) / Bucket;
            for (int bz = bz0; bz <= bz1; bz++)
                for (int bx = bx0; bx <= bx1; bx++)
                {
                    var list = _buckets[bx + bz * _across];
                    if (list is null) continue;
                    for (int k = 0; k < list.Count; k++)
                    {
                        var (prefab, cells) = list[k];
                        if (prefab is not null && ReferenceEquals(prefab, ownTile)) continue;
                        if (bx > Math.Max(bx0, cells.X0 / Bucket) || bz > Math.Max(bz0, cells.Z0 / Bucket)) continue;
                        var near = new GridRect(Math.Max(area.X0, cells.X0 - reach), Math.Max(area.Z0, cells.Z0 - reach),
                            Math.Min(area.X1, cells.X1 + reach), Math.Min(area.Z1, cells.Z1 + reach));
                        if (near.IsEmpty) continue;
                        if (result is null)
                        {
                            result = new float[width * (area.Z1 - area.Z0)];
                            Array.Fill(result, float.MaxValue);
                        }
                        for (int z = near.Z0; z < near.Z1; z++)
                        {
                            int dz = Math.Max(0, Math.Max(cells.Z0 - z, z - cells.Z1 + 1));
                            for (int x = near.X0; x < near.X1; x++)
                            {
                                int dx = Math.Max(0, Math.Max(cells.X0 - x, x - cells.X1 + 1));
                                int i = (z - area.Z0) * width + x - area.X0;
                                result[i] = Math.Min(result[i], MathF.Sqrt(dx * dx + dz * dz));
                            }
                        }
                    }
                }
            return result;
        }
    }

    public static GridRect Flatten(World world, GridRect cells, int height, int blend, EditSession session, bool spareRoads = true,
        PrefabLibrary? library = null, PrefabInstance? ownTile = null) =>
        Flatten(world, cells, height, blend, session, spareRoads, library, ownTile, null);

    /// <summary>
    /// As above. <paramref name="onLevelled"/> receives each cell levelled or blended, also where its height was right already.
    /// The ground in <paramref name="tunnels"/>, also that of the POIs beside a town, stays, and the blend is over before it.
    /// </summary>
    internal static GridRect Flatten(World world, GridRect cells, int height, int blend, EditSession session, bool spareRoads,
        PrefabLibrary? library, PrefabInstance? ownTile, StreetTileIndex? streetTiles, Action<int, int>? onLevelled = null, StreetTileIndex? tunnels = null)
    {
        var area = new GridRect(cells.X0 - blend - 1, cells.Z0 - blend - 1, cells.X1 + blend + 1, cells.Z1 + blend + 1)
            .Clamp(world.Size, world.Size);
        if (area.IsEmpty) return GridRect.Empty;
        session.Touch(world.Height, area);
        ushort flat = World.MetresToHeight(height);
        var roadDistance = spareRoads && blend > 0 ? RoadDistance(world, area, RoadClearance) : null;
        var tileDistance = streetTiles is not null ? streetTiles.DistanceTo(area, ownTile)
            : world.Prefabs.Any(p => p.Group is not null)
                ? new StreetTileIndex(world, library ?? PrefabLibrary.Empty).DistanceTo(area, ownTile)
                : library is null ? null : StreetTileDistance(world, area, library, ownTile);
        var tunnelDistance = tunnels?.DistanceTo(area, null, blend);
        int width = area.X1 - area.X0;
        for (int z = area.Z0; z < area.Z1; z++)
        {
            int dz = z < cells.Z0 ? cells.Z0 - z : z >= cells.Z1 ? z - (cells.Z1 - 1) : 0;
            for (int x = area.X0; x < area.X1; x++)
            {
                int i = (z - area.Z0) * width + x - area.X0;
                float tile = tileDistance?[i] ?? float.MaxValue;
                float tunnel = tunnelDistance?[i] ?? float.MaxValue;
                if (tile == 0 || tunnel == 0) continue;
                int dx = x < cells.X0 ? cells.X0 - x : x >= cells.X1 ? x - (cells.X1 - 1) : 0;
                if (dx == 0 && dz == 0)
                {
                    world.Height[x, z] = flat;
                    onLevelled?.Invoke(x, z);
                    continue;
                }
                if (blend == 0) continue;
                float away = MathF.Sqrt(dx * dx + dz * dz), t = Math.Max(away / blend, away / (away + tunnel));
                if (t >= 1) continue;
                float r = Math.Min((roadDistance?[i] ?? float.MaxValue) / RoadClearance, tile / StreetTileClearance);
                if (r <= 0) continue;
                onLevelled?.Invoke(x, z);
                float s = BlendFraction(t, r, roadDistance is not null);
                ushort raw = world.Height[x, z];
                if (raw == flat) continue;
                float current = World.HeightToMetres(raw);
                world.Height[x, z] = World.MetresToHeight(current * s + height * (1 - s));
            }
        }
        return area;
    }

    internal static float BlendFraction(float t, float clearance, bool hasRoads)
    {
        float s = t * t * (3 - 2 * t);
        if (!hasRoads && clearance >= 1) return s;
        float r = Math.Min(clearance, 1);
        return 1 - (1 - s) * r * r * (3 - 2 * r);
    }

    /// <summary>The distance to the nearest protected street tile, zero inside its footprint.</summary>
    private static float[]? StreetTileDistance(World world, GridRect area, PrefabLibrary library, PrefabInstance? ownTile)
    {
        int reach = StreetTileClearance;
        int width = area.X1 - area.X0;
        float[]? result = null;
        foreach (var prefab in world.Prefabs)
        {
            if (ReferenceEquals(prefab, ownTile) || library.Find(prefab.Name) is not { IsStreetTile: true } info) continue;
            var cells = Footprint(world, info, prefab.Position.X, prefab.Position.Z, prefab.Rotation).Clamp(world.Size, world.Size);
            if (cells.IsEmpty) continue;
            var near = new GridRect(Math.Max(area.X0, cells.X0 - reach), Math.Max(area.Z0, cells.Z0 - reach),
                Math.Min(area.X1, cells.X1 + reach), Math.Min(area.Z1, cells.Z1 + reach));
            if (near.IsEmpty) continue;
            if (result is null)
            {
                result = new float[width * (area.Z1 - area.Z0)];
                Array.Fill(result, float.MaxValue);
            }
            for (int z = near.Z0; z < near.Z1; z++)
            {
                int dz = Math.Max(0, Math.Max(cells.Z0 - z, z - cells.Z1 + 1));
                for (int x = near.X0; x < near.X1; x++)
                {
                    int dx = Math.Max(0, Math.Max(cells.X0 - x, x - cells.X1 + 1));
                    int i = (z - area.Z0) * width + x - area.X0;
                    result[i] = Math.Min(result[i], MathF.Sqrt(dx * dx + dz * dz));
                }
            }
        }
        return result;
    }

    /// <summary>
    /// The distance (in metres, up to <paramref name="reach"/>) from each cell of <paramref name="area"/> to the
    /// nearest road pixel, row by row; null when there are no roads near.
    /// </summary>
    internal static float[]? RoadDistance(World world, GridRect area, int reach, Func<int, int, bool>? counts = null)
    {
        int w = area.X1 - area.X0, d = area.Z1 - area.Z0;
        float[]? result = null;
        foreach (var (x, z, paint) in RoadCells.Near(world, area, reach))
        {
            if (!RoadPaint.IsRoad(paint) || counts?.Invoke(x, z) == false) continue;
            if (result is null)
            {
                result = new float[w * d];
                Array.Fill(result, float.MaxValue);
            }
            for (int nz = Math.Max(area.Z0, z - reach); nz < Math.Min(area.Z1, z + reach + 1); nz++)
                for (int nx = Math.Max(area.X0, x - reach); nx < Math.Min(area.X1, x + reach + 1); nx++)
                {
                    int i = (nz - area.Z0) * w + nx - area.X0;
                    float dist = MathF.Sqrt((nx - x) * (nx - x) + (nz - z) * (nz - z));
                    if (dist < result[i]) result[i] = dist;
                }
        }
        return result;
    }

    /// <summary>A road this close (in metres) to a footprint meets it, and the prefab takes the road's height.</summary>
    public const int RoadTouch = 3;

    /// <summary>
    /// The ground height (whole metres) of the road that meets <paramref name="cells"/>: the median of the road pixels
    /// within <see cref="RoadTouch"/> m of them, or null when no road comes that close.
    /// </summary>
    public static int? RoadGround(World world, GridRect cells)
    {
        var heights = new List<float>();
        foreach (var (x, z) in RoadCells.Touching(world, cells, RoadTouch))
            heights.Add(World.HeightToMetres(world.Height[x, z]));
        if (heights.Count == 0) return null;
        heights.Sort();
        return (int)MathF.Round(heights[heights.Count / 2]);
    }

    /// <summary>
    /// A road beside a prefab more than this far (in metres) above or below its ground is flagged (1.1 m or more, as
    /// shown). A step of one block is left alone: players and vehicles get over it, and RWG leaves many (2026-10-31).
    /// </summary>
    public const float RoadStep = 1.05f;

    /// <summary>
    /// How far (in metres) the road that meets <paramref name="cells"/> strays above or below the prefab's ground at
    /// worst: the road pixels within <see cref="RoadTouch"/> m, against <paramref name="ground"/>. Zero when no road
    /// comes that close. On a slope a flat prefab can only meet the road level at one point, so this grows with the grade.
    /// </summary>
    public static float RoadMismatch(World world, GridRect cells, int ground)
    {
        float worst = 0;
        foreach (var (x, z) in RoadCells.Touching(world, cells, RoadTouch))
            worst = Math.Max(worst, MathF.Abs(World.HeightToMetres(world.Height[x, z]) - ground));
        return worst;
    }

    /// <summary>
    /// Where the 150 m street tile grid starts (0 to 149 m east and north) near grid point (gx, gz): that of the
    /// nearest street tile within two tiles, else null.
    /// </summary>
    private static (int X, int Z)? TileGridOffset(World world, PrefabLibrary library, float gx, float gz,
        IReadOnlyCollection<PrefabInstance>? ignore, IReadOnlyList<PrefabInstance>? among = null)
    {
        (int, int)? best = null;
        float bestD = 2f * StreetTileSize * 2 * StreetTileSize;
        foreach (var p in among ?? world.Prefabs)
        {
            if (ignore?.Contains(p) == true || library.Find(p.Name) is not { IsStreetTile: true }) continue;
            int x = world.WorldToGrid(p.Position.X), z = world.WorldToGrid(p.Position.Z);
            float dx = x + StreetTileSize / 2f - gx, dz = z + StreetTileSize / 2f - gz;
            if (dx * dx + dz * dz >= bestD) continue;
            bestD = dx * dx + dz * dz;
            best = (((x % StreetTileSize) + StreetTileSize) % StreetTileSize, ((z % StreetTileSize) + StreetTileSize) % StreetTileSize);
        }
        return best;
    }

    /// <param name="among">The prefabs to look through, when the caller already has the street tiles; null for the whole world.</param>
    internal static (int X, int Z)? SnapTileCorner(World world, PrefabLibrary library, float gx, float gz,
        IReadOnlyCollection<PrefabInstance>? ignore, IReadOnlyList<PrefabInstance>? among = null)
    {
        if (TileGridOffset(world, library, gx, gz, ignore, among) is not { } offset) return null;
        int tx = (int)MathF.Floor((gx - offset.X) / StreetTileSize) * StreetTileSize + offset.X;
        int tz = (int)MathF.Floor((gz - offset.Z) / StreetTileSize) * StreetTileSize + offset.Z;
        return (world.GridToWorld(tx), world.GridToWorld(tz));
    }

    /// <summary>
    /// The spot for <paramref name="info"/> centred on grid point (<paramref name="gx"/>, <paramref name="gz"/>).
    /// Street tiles snap to the 150 m grid of a street tile nearby (unless <paramref name="snapTiles"/> is false) and take
    /// the height of a neighbouring tile; POIs snap into a street-tile lot under the cursor when they fit
    /// (<paramref name="lot"/>). Otherwise a prefab that meets a road takes the road's height, so the road stays as
    /// drawn and meets it level, else it sits on the median ground. In a lot the POI faces the street, turned
    /// <paramref name="lotTurns"/> quarter turns more (#37). With <paramref name="faceStreetIfTurnedDoesNotFit"/>, a POI
    /// that doesn't fit the lot turned that way faces the street instead, if it fits like that (a dragged POI, #42).
    /// With <paramref name="snapLots"/> false (Alt held, #60) a POI goes where it's put, even over a lot.
    /// </summary>
    public static PrefabSpot SpotAt(World world, PrefabLibrary library, PrefabInfo info, float gx, float gz, int rotation,
        out LotSnap? lot, IReadOnlyCollection<PrefabInstance>? ignore = null, bool snapTiles = true, int lotTurns = 0,
        bool faceStreetIfTurnedDoesNotFit = false, bool snapLots = true)
    {
        if (faceStreetIfTurnedDoesNotFit && snapLots && (lotTurns & 3) != 0)
        {
            var turned = SpotAt(world, library, info, gx, gz, rotation, out lot, ignore, snapTiles, lotTurns);
            if (lot is not { Fits: false }) return turned;
            var facing = SpotAt(world, library, info, gx, gz, rotation, out var facingLot, ignore, snapTiles, 0);
            if (facingLot is { Fits: true })
            {
                lot = facingLot;
                return facing;
            }
            return turned;
        }
        lot = null;
        rotation &= 3;
        // Towns start their 150 m grid at the corner they were drawn from, so follow the grid of the nearest street
        // tile. With none close by the tile goes where it's put: the game only reads each prefab's position.
        if (info.IsStreetTile && snapTiles && SnapTileCorner(world, library, gx, gz, ignore) is { } corner)
        {
            var (x, z) = corner;
            var cells = Footprint(world, info, x, z, rotation);
            int ground = NeighbourTileGround(world, library, info, x, z, rotation, ignore)
                         ?? RoadGround(world, cells) ?? MedianGround(world, cells);
            return new PrefabSpot(x, PrefabY(info, ground), z, rotation);
        }

        if (snapLots && !info.IsPart && !info.IsStreetTile && FindLot(world, library, info, gx, gz, ignore, lotTurns) is { } found)
        {
            lot = found;
            if (found.Fits) return found.Spot;
        }

        var (sx, sz) = info.Footprint(rotation);
        int wx = world.GridToWorld((int)MathF.Round(gx - sx / 2f)), wz = world.GridToWorld((int)MathF.Round(gz - sz / 2f));
        var footprint = Footprint(world, info, wx, wz, rotation);
        int at = (info.IsStreetTile ? NeighbourTileGround(world, library, info, wx, wz, rotation, ignore) : null)
                 ?? (info.IsPart ? null : RoadGround(world, footprint)) ?? MedianGround(world, footprint);
        return new PrefabSpot(wx, PrefabY(info, at), wz, rotation);
    }

    /// <summary>True for a street tile, false for a POI, and null for a part or a prefab that isn't known.</summary>
    internal static bool? KindOf(PrefabInstance p, PrefabInfo? info)
    {
        var facts = info is null ? p.Group?.Facts?.GetValueOrDefault(p.Name) : null;
        return (info?.IsPart ?? facts?.IsPart) == false ? info?.IsStreetTile ?? facts?.IsStreetTile : null;
    }

    /// <summary>Placed prefabs that are street tiles (<paramref name="tiles"/>) or POIs (not tiles or parts), with their footprints.</summary>
    private static IEnumerable<(PrefabInstance Prefab, GridRect Cells)> PlacedAround(World world, PrefabLibrary library, bool tiles,
        IReadOnlyCollection<PrefabInstance>? ignore, IReadOnlyList<PrefabInstance>? among = null)
    {
        foreach (var p in among ?? world.Prefabs)
        {
            if (ignore?.Contains(p) == true) continue;
            if (KindOf(p, library.Find(p.Name)) != tiles) continue;
            yield return (p, PlacedGroupSites.Footprint(world, p, library));
        }
    }

    /// <summary>
    /// Moves a POI's spot up to <paramref name="snap"/> metres each way so its edges meet the edges of street tiles
    /// nearby: against a tile's side from outside, flush with its side from inside, or lined up with the side of a
    /// tile beside it. Each axis snaps to the nearest such edge on its own, and the height is taken again for the new
    /// ground. Street tiles and parts don't snap.
    /// </summary>
    public static PrefabSpot SnapToTiles(World world, PrefabLibrary library, PrefabInfo info, PrefabSpot spot, int snap,
        IReadOnlyCollection<PrefabInstance>? ignore = null)
    {
        if (SnapToTileEdge(world, library, info, spot, snap, ignore) is not { } corner) return spot;
        var (x, z) = corner;
        // Same ground as SpotAt: a road that meets the POI sets its height, so snapping doesn't leave a lip.
        var cells = Footprint(world, info, x, z, spot.Rotation);
        return new PrefabSpot(x, PrefabY(info, RoadGround(world, cells) ?? MedianGround(world, cells)), z, spot.Rotation);
    }

    internal static (int X, int Z)? SnapToTileEdge(World world, PrefabLibrary library, PrefabInfo info, PrefabSpot spot,
        int snap, IReadOnlyCollection<PrefabInstance>? ignore, IReadOnlyList<PrefabInstance>? among = null)
    {
        if (info.IsStreetTile || info.IsPart || snap <= 0) return null;
        var r = Footprint(world, info, spot.X, spot.Z, spot.Rotation);
        int? bestX = null, bestZ = null;
        void Try(ref int? best, int delta)
        {
            if (Math.Abs(delta) <= snap && (best is null || Math.Abs(delta) < Math.Abs(best.Value))) best = delta;
        }
        foreach (var (_, o) in PlacedAround(world, library, tiles: true, ignore, among))
        {
            // How far apart the two are across each axis (0 or less when their ranges overlap).
            int gapX = Math.Max(o.X0 - r.X1, r.X0 - o.X1), gapZ = Math.Max(o.Z0 - r.Z1, r.Z0 - o.Z1);
            if (gapZ <= snap)
            {
                // Level with the tile north to south: against its east or west side, outside or in. Off its north or
                // south end, line up with its sides instead.
                if (gapZ < 0) { Try(ref bestX, o.X1 - r.X0); Try(ref bestX, o.X0 - r.X1); }
                Try(ref bestX, o.X0 - r.X0);
                Try(ref bestX, o.X1 - r.X1);
            }
            if (gapX <= snap)
            {
                if (gapX < 0) { Try(ref bestZ, o.Z1 - r.Z0); Try(ref bestZ, o.Z0 - r.Z1); }
                Try(ref bestZ, o.Z0 - r.Z0);
                Try(ref bestZ, o.Z1 - r.Z1);
            }
        }
        return bestX is null && bestZ is null ? null : (spot.X + (bestX ?? 0), spot.Z + (bestZ ?? 0));
    }

    /// <summary>
    /// The prefabs of its own kind a POI or street tile at <paramref name="spot"/> covers (their centre lies inside its
    /// footprint), which placing or dropping it there replaces. Empty for parts.
    /// </summary>
    public static List<PrefabInstance> Covered(World world, PrefabLibrary library, PrefabInfo info, PrefabSpot spot,
        IReadOnlyCollection<PrefabInstance>? ignore = null)
    {
        if (info.IsPart) return [];
        var r = Footprint(world, info, spot.X, spot.Z, spot.Rotation);
        return PlacedAround(world, library, info.IsStreetTile, ignore)
            .Where(o => CentreInside(o.Cells, r))
            .Select(o => o.Prefab)
            .ToList();
    }

    /// <summary>Whether a prefab on <paramref name="cells"/> is covered by one on <paramref name="cover"/>.</summary>
    internal static bool CentreInside(GridRect cells, GridRect cover) =>
        cells.X0 + cells.X1 >= 2 * cover.X0 && cells.X0 + cells.X1 < 2 * cover.X1 &&
        cells.Z0 + cells.Z1 >= 2 * cover.Z0 && cells.Z0 + cells.Z1 < 2 * cover.Z1;

    /// <summary>
    /// The street tile a tile at <paramref name="spot"/> would partly overlap, which stops it being placed there (one
    /// whose centre it covers is replaced instead, so pass those in <paramref name="ignore"/>). Null for POIs.
    /// </summary>
    public static PrefabInstance? TileInTheWay(World world, PrefabLibrary library, PrefabInfo info, PrefabSpot spot,
        IReadOnlyCollection<PrefabInstance>? ignore = null)
    {
        if (!info.IsStreetTile) return null;
        var r = Footprint(world, info, spot.X, spot.Z, spot.Rotation);
        return PlacedAround(world, library, tiles: true, ignore)
            .Where(o => o.Cells.X0 < r.X1 && o.Cells.X1 > r.X0 && o.Cells.Z0 < r.Z1 && o.Cells.Z1 > r.Z0)
            .Select(o => o.Prefab)
            .FirstOrDefault();
    }

    private const string ReplacesBridge = "That would replace part of a bridge.";

    /// <summary>
    /// Why a prefab can't go to <paramref name="spot"/>, or null when it can: a street tile would partly overlap another
    /// one, or a prefab it covers (<paramref name="covered"/>) is part of a placed POI group or a bridge. Bridges are taken
    /// down by their records, so a piece removed some other way would break them. <paramref name="ignore"/> has the
    /// prefabs that leave their place: the one that moves or is replaced, and what goes with it. <paramref name="flatten"/> says
    /// whether the ground is levelled there, whose blend must not reach a tunnel's ground.
    /// </summary>
    public static string? Blocked(World world, PrefabLibrary library, PrefabInfo info, PrefabSpot spot,
        IReadOnlyCollection<PrefabInstance> covered, BridgeOwners? bridges, IReadOnlyCollection<PrefabInstance>? ignore = null,
        IReadOnlyList<PlacedTunnel>? tunnels = null, bool flatten = true, GridRect? from = null) =>
        Blocked(world, library, info, spot, covered, bridges, ignore ?? [],
            "Move it clear, or over that tile's middle to replace it.", "Move it somewhere else, or delete the bridge first.")
            ?? TunnelBlocked(world, info, spot, tunnels, flatten, from);

    private static string? Blocked(World world, PrefabLibrary library, PrefabInfo info, PrefabSpot spot,
        IReadOnlyCollection<PrefabInstance> covered, BridgeOwners? bridges, IReadOnlyCollection<PrefabInstance> ignore,
        string tileHint, string bridgeHint)
    {
        if (TileInTheWay(world, library, info, spot, [.. ignore, .. covered]) is { } clash)
            return $"Street tiles can't overlap: this one would overlap {clash.Name}. {tileHint}";
        if (covered.FirstOrDefault(p => p.Group is not null)?.Group is { } group) return GroupBlocked(group);
        return bridges is not null && covered.Any(bridges.IsBridgePiece) ? $"{ReplacesBridge} {bridgeHint}" : null;
    }

    /// <summary>
    /// Why a prefab or its blend would be too close to a tunnel, or null if clear. One that stood at <paramref name="from"/> can stay as
    /// near as it was: its new blend ends before the tunnel's ground.
    /// </summary>
    public static string? TunnelBlocked(World world, PrefabInfo info, PrefabSpot spot, IReadOnlyList<PlacedTunnel>? tunnels,
        bool flatten = true, GridRect? from = null) =>
        !info.IsPart && TooCloseToTunnel(tunnels, Footprint(world, info, spot.X, spot.Z, spot.Rotation), info, flatten, from)
            ? LocalizedText.Shared.Get("Tunnel_NearPrefab") : null;

    internal static bool TooCloseToTunnel(IReadOnlyList<PlacedTunnel>? tunnels, GridRect cells, PrefabInfo info, bool flatten,
        GridRect? from = null)
    {
        if (tunnels is not { Count: > 0 }) return false;
        if (TunnelBuffer.Overlaps(tunnels, cells)) return true;
        if (!flatten) return false;
        var ground = TunnelBuffer.GroundOf(tunnels);
        long distance = TunnelBuffer.DistanceSquared(ground, cells);
        int blend = info.IsStreetTile ? StreetTileBlend : PoiBlend;
        return distance < blend * blend && !(from is { } old && distance >= TunnelBuffer.DistanceSquared(ground, old));
    }

    /// <summary>The ground of the tunnels, for a blend to end before. Null when there are none.</summary>
    internal static StreetTileIndex? TunnelGround(World world, PrefabLibrary? library, IReadOnlyList<PlacedTunnel>? tunnels) =>
        tunnels is not { Count: > 0 } ? null
            : new(world, library ?? PrefabLibrary.Empty, TunnelBuffer.GroundOf(tunnels), protectGroups: false, protectTiles: false);

    /// <summary>The ground height of a street tile sharing an edge with this one, so streets meet level.</summary>
    internal static int? NeighbourTileGround(World world, PrefabLibrary library, PrefabInfo info, int x, int z, int rotation,
        IReadOnlyCollection<PrefabInstance>? ignore)
    {
        var (sx, sz) = info.Footprint(rotation);
        foreach (var p in world.Prefabs)
        {
            if (ignore?.Contains(p) == true || library.Find(p.Name) is not { IsStreetTile: true } other) continue;
            var (ox, oz) = other.Footprint(p.Rotation);
            bool touchX = p.Position.X == x + sx || p.Position.X + ox == x;
            bool touchZ = p.Position.Z == z + sz || p.Position.Z + oz == z;
            bool overlapX = p.Position.X < x + sx && p.Position.X + ox > x;
            bool overlapZ = p.Position.Z < z + sz && p.Position.Z + oz > z;
            if ((touchX && overlapZ) || (touchZ && overlapX)) return GroundUnder(other, p.Position.Y);
        }
        return null;
    }

    /// <summary>
    /// The POI lot of a placed street tile under grid point (gx, gz), and where RWG would put
    /// <paramref name="poi"/> in it (StreetTile.SpawnMarkerPartsAndPrefabs): turned to face the lot's street
    /// and pushed against that side, at the tile's ground level. Tiles offer overlapping lots of different
    /// sizes; the smallest one the POI fits wins, else the largest so the caller can say it is too big.
    /// </summary>
    public static LotSnap? FindLot(World world, PrefabLibrary library, PrefabInfo poi, float gx, float gz,
        IReadOnlyCollection<PrefabInstance>? ignore = null, int turns = 0)
    {
        float wx = gx - world.Size / 2f, wz = gz - world.Size / 2f;
        LotSnap? best = null;
        foreach (var tile in world.Prefabs)
        {
            if (ignore?.Contains(tile) == true || library.Find(tile.Name) is not { } info || info.Markers.Count == 0) continue;
            var (tx, tz) = info.Footprint(tile.Rotation);
            if (wx < tile.Position.X || wz < tile.Position.Z || wx >= tile.Position.X + tx || wz >= tile.Position.Z + tz) continue;
            foreach (var m in info.RotatedMarkers(tile.Rotation))
            {
                if (m.Type != MarkerType.POISpawn) continue;
                int lx = tile.Position.X + m.Start.X, lz = tile.Position.Z + m.Start.Z;
                if (wx < lx || wz < lz || wx >= lx + m.Size.X || wz >= lz + m.Size.Z) continue;

                var spot = LotSpot(new PrefabSpot(tile.Position.X, tile.Position.Y, tile.Position.Z, tile.Rotation), m, poi, turns);
                var (sx, sz) = poi.Footprint(spot.Rotation);
                bool fits = sx <= m.Size.X && sz <= m.Size.Z;
                var snap = new LotSnap(tile, m, lx, lz, fits, spot);
                long area = (long)m.Size.X * m.Size.Z, bestArea = best is null ? 0 : (long)best.Lot.Size.X * best.Lot.Size.Z;
                if (best is null || fits && (!best.Fits || area < bestArea) || !fits && !best.Fits && area > bestArea) best = snap;
            }
            if (best is not null) return best;
        }
        return null;
    }

    /// <summary>
    /// Where RWG puts <paramref name="poi"/> in lot <paramref name="lot"/> (already turned with its parent) of a
    /// parent prefab at <paramref name="parent"/>: turned to face the lot's street, pushed against that side, and
    /// on the parent's level. <paramref name="turns"/> turns it that many quarter turns more, still against the street side.
    /// </summary>
    public static PrefabSpot LotSpot(PrefabSpot parent, PrefabMarker lot, PrefabInfo poi, int turns = 0)
    {
        int rotation = (parent.Rotation + poi.RotationToFaceNorth + lot.Rotations + turns) & 3;
        var (sx, sz) = poi.Footprint(rotation);
        int x = parent.X + lot.Start.X, z = parent.Z + lot.Start.Z;
        // The lot's start and size are already turned with the parent, its Rotations are not: its street side
        // (0 north, 1 west, 2 south, 3 east) turns with the parent too.
        switch ((parent.Rotation + lot.Rotations) & 3)
        {
            case 0: x += lot.Size.X / 2 - sx / 2; z += lot.Size.Z - sz; break;
            case 1: z += lot.Size.Z / 2 - sz / 2; break;
            case 2: x += lot.Size.X / 2 - sx / 2; break;
            case 3: z += lot.Size.Z / 2 - sz / 2; x += lot.Size.X - sx; break;
        }
        return new PrefabSpot(x, parent.Y + lot.Start.Y + poi.YOffset, z, rotation);
    }

    /// <summary>Things to warn about for a prefab at <paramref name="spot"/>, each a short phrase.</summary>
    public static List<string> Check(World world, PrefabLibrary library, PrefabInfo info, PrefabSpot spot,
        IReadOnlyCollection<PrefabInstance>? ignore = null, bool snappedToLot = false, IReadOnlyList<PlacedTunnel>? tunnels = null,
        bool flatten = true, GridRect? from = null)
    {
        var problems = new List<string>();
        var cells = Footprint(world, info, spot.X, spot.Z, spot.Rotation);
        if (cells.X0 < 0 || cells.Z0 < 0 || cells.X1 > world.Size || cells.Z1 > world.Size) problems.Add("outside the world");
        if (spot.Y < 2) problems.Add("too low (under 2 m)");
        if (info.IsPart) return problems;
        if (TooCloseToTunnel(tunnels, cells, info, flatten && !snappedToLot, from)) problems.Add(LocalizedText.Shared.Get("Tunnel_Near"));

        foreach (var p in world.Prefabs)
        {
            if (ignore?.Contains(p) == true || library.Find(p.Name) is not { IsPart: false } other) continue;
            // Tiles clash with tiles, POIs with POIs; a POI on a street tile is a town, not an overlap.
            if (other.IsStreetTile != info.IsStreetTile) continue;
            var o = Footprint(world, p, library);
            if (o.X0 < cells.X1 && o.X1 > cells.X0 && o.Z0 < cells.Z1 && o.Z1 > cells.Z0)
            {
                problems.Add("overlaps " + p.Name);
                break;
            }
        }

        var c = cells.Clamp(world.Size, world.Size);
        if (c.IsEmpty) return problems;
        long wet = 0;
        int lo = int.MaxValue, hi = int.MinValue;
        for (int z = c.Z0; z < c.Z1; z++)
            for (int x = c.X0; x < c.X1; x++)
            {
                float h = World.HeightToMetres(world.Height[x, z]);
                byte water = world.Water?[x, z] ?? 0;
                if (water > 0 && h <= water + 0.5f) wet++;
                int ceil = (int)MathF.Ceiling(h);
                lo = Math.Min(lo, ceil);
                hi = Math.Max(hi, ceil);
            }
        if (wet > 0 && !info.IsBridge) problems.Add($"{Math.Max(1, wet * 100 / ((long)(c.X1 - c.X0) * (c.Z1 - c.Z0)))}% under water");
        if (!snappedToLot && hi - lo > MaxGroundVariation) problems.Add($"ground varies by {hi - lo} m");
        if (!snappedToLot && RoadMismatch(world, cells, info.RoadLevelAbove(spot.Y)) is var step and > RoadStep)
            problems.Add($"the road beside it is up to {step:0.0} m off its ground, so they won't meet level (flatten the road and ground there first)");
        return problems;
    }

    /// <summary>
    /// Adds a prefab at <paramref name="spot"/> and, if asked, flattens the ground under it. A POI in a
    /// street-tile lot is left on the tile's ground.
    /// </summary>
    public static PrefabInstance Place(World world, PrefabInfo info, PrefabSpot spot, bool flatten, EditSession session,
        bool snappedToLot = false, PrefabLibrary? library = null, IReadOnlyList<PlacedTunnel>? tunnels = null,
        GridRect? from = null)
    {
        var cells = Footprint(world, info, spot.X, spot.Z, spot.Rotation);
        if (TunnelBlocked(world, info, spot, tunnels, flatten && !snappedToLot, from) is { } reason)
            throw new EditRefusedException(reason);
        var instance = new PrefabInstance { Name = info.Name, Position = spot.Position, Rotation = spot.Rotation };
        session.TouchList(world.Prefabs, p => p.Clone(), cells.Clamp(world.Size, world.Size));
        world.Prefabs.Add(instance);
        if (flatten && !snappedToLot && !info.IsPart) FlattenUnder(world, info, cells, instance, session, library, tunnels);
        return instance;
    }

    /// <summary>
    /// What lies wholly on <paramref name="prefab"/> and moves, turns and goes with it: the POIs and parts on a
    /// street tile, or the parts (cars, props) on a POI. Not a piece of a tunnel: it belongs to the mountain under them.
    /// </summary>
    public static List<PrefabInstance> Contents(World world, PrefabLibrary library, PrefabInstance prefab)
    {
        if (library.Find(prefab.Name) is not { IsPart: false } info) return [];
        return Contents(world, library, prefab, Footprint(world, prefab, library), info.IsStreetTile);
    }

    /// <summary>The same, with the saved size of a prefab the library doesn't have.</summary>
    internal static List<PrefabInstance> Contents(World world, PrefabLibrary library, PrefabInstance prefab, StoredPrefabInfo? stored)
    {
        if (stored is not { IsPart: false } || library.Find(prefab.Name) is not null) return Contents(world, library, prefab);
        var (sx, sz) = stored.Footprint(prefab.Rotation);
        int x = world.WorldToGrid(prefab.Position.X), z = world.WorldToGrid(prefab.Position.Z);
        return Contents(world, library, prefab, new GridRect(x, z, x + sx, z + sz), stored.IsStreetTile);
    }

    internal static List<PrefabInstance> Contents(World world, PrefabLibrary library, PrefabInstance prefab,
        GridRect bounds, bool isStreetTile)
    {
        var result = new List<PrefabInstance>();
        foreach (var p in world.Prefabs)
        {
            if (ReferenceEquals(p, prefab) || p.Group is not null || TunnelPrefabs.IsPiece(p.Name) || library.Find(p.Name) is not { IsStreetTile: false } other) continue;
            if (!isStreetTile && !other.IsPart) continue;
            var r = Footprint(world, p, library);
            if (r.X0 >= bounds.X0 && r.Z0 >= bounds.Z0 && r.X1 <= bounds.X1 && r.Z1 <= bounds.Z1) result.Add(p);
        }
        return result;
    }

    /// <summary>
    /// Moves <paramref name="prefab"/> to <paramref name="spot"/>; what lies on it (<see cref="Contents"/>) moves
    /// and turns with it. The ground at the new place is flattened if asked; the old place keeps its flattened ground.
    /// </summary>
    public static void Move(World world, PrefabLibrary library, PrefabInstance prefab, PrefabSpot spot, bool flatten,
        EditSession session, bool snappedToLot = false, IReadOnlyList<PlacedTunnel>? tunnels = null)
    {
        RefuseGrouped(prefab);
        if (library.Find(prefab.Name) is not { } info) return;
        var before = Footprint(world, prefab, library);
        if (TunnelBlocked(world, info, spot, tunnels, flatten && !snappedToLot, before) is { } reason)
            throw new EditRefusedException(reason);
        var contents = Contents(world, library, prefab);
        session.TouchList(world.Prefabs, p => p.Clone(), before.Clamp(world.Size, world.Size));

        var (tx, tz) = info.Footprint(prefab.Rotation);
        int turns = (spot.Rotation - prefab.Rotation) & 3;
        int dy = spot.Y - prefab.Position.Y;
        foreach (var p in contents)
        {
            var (px, pz) = library.Find(p.Name)!.Footprint(p.Rotation);
            // Position on the tile, turned with it one quarter turn (counter-clockwise) at a time.
            int lx = p.Position.X - prefab.Position.X, lz = p.Position.Z - prefab.Position.Z;
            int w = tx, d = tz;
            for (int i = 0; i < turns; i++)
            {
                (lx, lz) = (d - (lz + pz), lx);
                (px, pz) = (pz, px);
                (w, d) = (d, w);
            }
            p.Position = new Int3(spot.X + lx, p.Position.Y + dy, spot.Z + lz);
            p.Rotation = (p.Rotation + turns) & 3;
        }
        prefab.Position = spot.Position;
        prefab.Rotation = spot.Rotation;

        var after = Footprint(world, info, spot.X, spot.Z, spot.Rotation);
        session.TouchList(world.Prefabs, p => p.Clone(), after.Clamp(world.Size, world.Size));
        if (flatten && !snappedToLot && !info.IsPart) FlattenUnder(world, info, after, prefab, session, library, tunnels);
    }

    /// <summary>
    /// Flattens a placed prefab's footprint and blends it into the ground around; roads outside it are left as drawn
    /// (the prefab takes a road's height instead, in <see cref="SpotAt"/>).
    /// </summary>
    private static void FlattenUnder(World world, PrefabInfo info, GridRect cells, PrefabInstance prefab, EditSession session,
        PrefabLibrary? library, IReadOnlyList<PlacedTunnel>? tunnels)
    {
        int ground = GroundUnder(info, prefab.Position.Y);
        Flatten(world, cells, ground, info.IsStreetTile ? StreetTileBlend : PoiBlend, session, true, library, prefab, null,
            tunnels: TunnelGround(world, library, tunnels));
    }

    /// <summary>
    /// Removes a prefab and everything on it (<see cref="Contents"/>). Returns how many were removed.
    /// <paramref name="stored"/> gives the size of a prefab the library doesn't have.
    /// </summary>
    public static int Delete(World world, PrefabLibrary library, PrefabInstance prefab, EditSession session,
        StoredPrefabInfo? stored = null)
    {
        RefuseGrouped(prefab);
        if (!world.Prefabs.Contains(prefab)) throw new ArgumentException("The prefab isn't in the list.", nameof(prefab));
        var doomed = Contents(world, library, prefab, stored);
        doomed.Add(prefab);
        var bounds = doomed.Aggregate(GridRect.Empty, (r, p) => r.Union(Footprint(world, p, library)));
        session.TouchList(world.Prefabs, p => p.Clone(), bounds.Clamp(world.Size, world.Size));
        return world.Prefabs.RemoveAll(doomed.Contains);
    }

    /// <summary>
    /// Works out what <see cref="Replace"/> would do with <paramref name="old"/>, without changing anything: the new
    /// prefab stands in the same place, facing the same way and on the same ground, or is fitted to the street-tile lot
    /// there. It is stricter than placing (<see cref="Blocked"/>), as nobody picks the spot of a bigger prefab: it may not
    /// go past the map's edge or overlap any part of a placed POI group or a bridge, unless the old one already did there.
    /// <paramref name="stored"/> gives the size, front and height offset of an old prefab the library doesn't have.
    /// </summary>
    public static ReplacePlan PlanReplace(World world, PrefabLibrary library, PrefabInstance old, PrefabInfo info,
        BridgeOwners? bridges = null, StoredPrefabInfo? stored = null, IReadOnlyList<PlacedTunnel>? tunnels = null,
        bool flatten = true)
    {
        if (!world.Prefabs.Contains(old)) throw new ArgumentException("The prefab isn't in the list.", nameof(old));
        var oldInfo = library.Find(old.Name);
        if (oldInfo is not null) stored = null;
        var (ox, oz) = oldInfo?.Footprint(old.Rotation) ?? stored?.Footprint(old.Rotation) ?? (1, 1);
        int x = world.WorldToGrid(old.Position.X), z = world.WorldToGrid(old.Position.Z);
        float cx = x + ox / 2f, cz = z + oz / 2f;
        int rotation = (old.Rotation - (oldInfo?.RotationToFaceNorth ?? stored?.RotationToFaceNorth ?? 0) + info.RotationToFaceNorth) & 3;
        int ground = oldInfo is not null ? GroundUnder(oldInfo, old.Position.Y)
            : old.Position.Y - 1 - (old.NeedsGroundLevelOffset ? 0 : old.GroundLevelOffset ?? stored?.YOffset ?? 0);

        // The old prefab's parts go with it, since they belong to its markers. The POIs on a street tile stay.
        var leaving = Contents(world, library, old, stored).Where(p => library.Find(p.Name)?.IsPart == true).ToHashSet();
        leaving.Add(old);

        PrefabSpot spot;
        LotSnap? inLot = null;
        if (info.IsStreetTile)
        {
            spot = new PrefabSpot(old.Position.X, PrefabY(info, ground), old.Position.Z, rotation);
        }
        else if (!info.IsPart && FindLot(world, library, info, cx, cz, leaving) is { Fits: true } lot)
        {
            spot = lot.Spot;
            inLot = lot;
        }
        else
        {
            var (sx, sz) = info.Footprint(rotation);
            spot = new PrefabSpot(world.GridToWorld((int)MathF.Round(cx - sx / 2f)), PrefabY(info, ground),
                world.GridToWorld((int)MathF.Round(cz - sz / 2f)), rotation);
        }

        var covered = Covered(world, library, info, spot, leaving);
        var oldCells = new GridRect(x, z, x + ox, z + oz);
        string? blocked = ReplaceBlocked(world, library, old, oldCells, info, spot, covered, bridges, leaving, tunnels, flatten && inLot is null);
        return new ReplacePlan(old, info, spot, inLot, covered, blocked)
        {
            Leaving = leaving,
            OldCells = oldCells,
            Warnings = blocked is null ? Check(world, library, info, spot, [.. leaving, .. covered], inLot is not null, tunnels, flatten, oldCells) : [],
        };
    }

    private static string? ReplaceBlocked(World world, PrefabLibrary library, PrefabInstance old, GridRect oldCells, PrefabInfo info,
        PrefabSpot spot, List<PrefabInstance> covered, BridgeOwners? bridges, IReadOnlyCollection<PrefabInstance> leaving,
        IReadOnlyList<PlacedTunnel>? tunnels, bool flatten)
    {
        if (GroupedReason(old) is { } grouped) return grouped;
        string kind = info.IsStreetTile ? "street tile" : info.IsPart ? "part" : "POI";
        var cells = Footprint(world, info, spot.X, spot.Z, spot.Rotation);
        // Ground the old prefab already stood on is no new overlap: a ramp's area reaches into the POI it ends at, for example.
        bool Meets(GridRect area) => GroupGroundEdit.Overlaps(area, cells) &&
            !Within(new GridRect(Math.Max(area.X0, cells.X0), Math.Max(area.Z0, cells.Z0),
                Math.Min(area.X1, cells.X1), Math.Min(area.Z1, cells.Z1)), oldCells);
        if (cells != cells.Clamp(world.Size, world.Size) && !Within(cells, oldCells))
            return $"The new {kind} would go past the edge of the map. Pick a smaller one, or move {old.Name} first.";
        if (info.IsPart) return null;

        if (PlacedAround(world, library, info.IsStreetTile, leaving)
                .FirstOrDefault(o => o.Prefab.Group is not null && Meets(o.Cells)).Prefab?.Group is { } group)
            return $"The new {kind} would overlap the placed POI group {group.Name}. {GroupBlocked(group)}";
        if (TooCloseToTunnel(tunnels, cells, info, flatten, oldCells))
            return LocalizedText.Shared.Format("Tunnel_NearReplacement", kind);
        const string hint = "Pick a smaller one, or delete the bridge first.";
        // Bridge prefabs that the project has no record of, as in a world made elsewhere, count too.
        if (!info.IsStreetTile && (bridges?.Areas(world, library).Any(Meets) == true ||
                PlacedAround(world, library, tiles: false, leaving).Any(o => library.Find(o.Prefab.Name)?.IsBridge == true &&
                    (Meets(o.Cells) || covered.Contains(o.Prefab)))))
            return "The new POI would overlap a bridge. " + hint;
        // A street tile swapped in place may lie under a ramp, but a tile it replaces takes what stands on it along.
        if (info.IsStreetTile && bridges is not null && covered.SelectMany(p => Contents(world, library, p)).Any(bridges.IsBridgePiece))
            return $"{ReplacesBridge} {hint}";
        return Blocked(world, library, info, spot, covered, bridges, leaving, "Move or delete that tile first.", hint);
    }

    private static bool Within(GridRect cells, GridRect box) =>
        cells.X0 >= box.X0 && cells.Z0 >= box.Z0 && cells.X1 <= box.X1 && cells.Z1 <= box.Z1;

    /// <summary>
    /// Swaps <paramref name="old"/> for <paramref name="info"/> as <see cref="PlanReplace"/> works out, and removes the
    /// prefabs that the new one covers. Throws <see cref="EditRefusedException"/> before it changes anything if the plan is
    /// blocked. Returns the new prefab and the lot it is in.
    /// </summary>
    public static (PrefabInstance Prefab, LotSnap? Lot) Replace(World world, PrefabLibrary library, PrefabInstance old,
        PrefabInfo info, bool flatten, EditSession session, StoredPrefabInfo? stored = null, BridgeOwners? bridges = null,
        IReadOnlyList<PlacedTunnel>? tunnels = null)
    {
        var plan = PlanReplace(world, library, old, info, bridges, stored, tunnels, flatten);
        if (plan.Blocked is { } reason) throw new EditRefusedException(reason);

        session.TouchList(world.Prefabs, p => p.Clone(), plan.OldCells.Clamp(world.Size, world.Size));
        var before = world.Prefabs.Take(world.Prefabs.IndexOf(old)).ToHashSet();
        // The old one goes first: when it is a part on a covered POI, deleting that POI would take it along.
        world.Prefabs.RemoveAll(plan.Leaving.Contains);
        foreach (var p in plan.Covered) Delete(world, library, p, session);
        int index = world.Prefabs.Count(before.Contains);

        var placed = Place(world, info, plan.Spot, flatten, session, plan.Lot is not null, library, tunnels, plan.OldCells);
        // Keep its place in the list, so prefabs.xml only changes on that line.
        world.Prefabs.Remove(placed);
        world.Prefabs.Insert(index, placed);
        return (placed, plan.Lot);
    }

    /// <summary>
    /// The parts RWG adds from a prefab's part markers (street furniture on tiles, cars and props on POIs): one
    /// part per marker group, picked by the markers' spawn chances, skipping parts tagged for other districts
    /// or overlapping one already chosen. <paramref name="district"/> is the town district the prefab is in.
    /// <paramref name="taken"/> carries the part footprints of a whole street tile across calls, as RWG keeps them.
    /// <para>
    /// The pick is RWG's own, and not a plain weighted pick on purpose (#21): each marker in turn adds its chance (over
    /// the group's total; 1 for a group of one) to a running sum and is taken if a fresh roll is at or under it. So the
    /// later markers in the order are favoured, and a group whose chances are all 0 takes its first marker (the sum is
    /// NaN, and no roll is over NaN). Town tiles and POIs shuffle each group first; RWG's wilderness POIs keep the
    /// markers in file order, which <paramref name="shuffle"/> false gives.
    /// </para>
    /// </summary>
    public static List<PrefabInstance> MarkerParts(PrefabLibrary library, PrefabInfo prefab, PrefabSpot spot, int seed,
        string? district = null, List<(int X0, int Z0, int X1, int Z1)>? taken = null, bool shuffle = true)
    {
        district ??= prefab.District;
        var rand = new Random(seed);
        var result = new List<PrefabInstance>();
        taken ??= [];
        var markers = prefab.RotatedMarkers(spot.Rotation).Where(m => m.Type == MarkerType.PartSpawn && m.Part is not null).ToList();
        foreach (var group in markers.GroupBy(m => m.Group))
        {
            var list = shuffle ? group.OrderBy(_ => rand.Next()).ToList() : group.ToList();
            float total = list.Count > 1 ? list.Sum(m => m.PartChance) : 1;
            float cumulative = 0;
            foreach (var m in list)
            {
                cumulative += m.PartChance / total;
                if (rand.NextSingle() > cumulative) continue;
                if (m.Tags.Length > 0 && (district is null
                    || !m.Tags.Split(',', StringSplitOptions.TrimEntries).Contains(district, StringComparer.OrdinalIgnoreCase))) continue;
                if (library.FindCandidate(m.Part!) is not { } part) continue;
                // The game turns part markers the other way round from POI lots.
                int markerTurns = m.Rotations switch { 1 => 3, 3 => 1, var r => r };
                int rotation = (spot.Rotation + part.RotationToFaceNorth + markerTurns) & 3;
                var (sx, sz) = part.Footprint(rotation);
                int x = spot.X + m.Start.X, z = spot.Z + m.Start.Z;
                if (taken.Any(b => b.X0 < x + sx - 1 && b.X1 > x + 1 && b.Z0 < z + sz - 1 && b.Z1 > z + 1)) continue;
                taken.Add((x, z, x + sx, z + sz));
                result.Add(new PrefabInstance { Name = part.Name, Position = new Int3(x, spot.Y + m.Start.Y, z), Rotation = rotation });
                break;
            }
        }
        return result;
    }
}
