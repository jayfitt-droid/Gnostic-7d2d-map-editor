using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.GameLink;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Validate;

public enum TourList { Issues, Traders, SpawnPoints, Tier5Pois, Towns }

/// <summary>A map location and the cell and heading to use when teleporting to it.</summary>
public sealed record TourStop(string Name, string Detail, int X, int Z, (int X, int Z, Facing? Facing) StandingCell)
{
    public bool CanTeleport { get; init; } = true;

    /// <summary>What a screen reader says for the stop's row.</summary>
    public string AccessibleName => $"{Name}, {Detail}";
}

public static class GameTour
{
    public static IReadOnlyList<TourStop> Build(World world, PrefabLibrary library, TourList list)
    {
        IEnumerable<TourStop> stops = list switch
        {
            TourList.Traders or TourList.Tier5Pois => Prefabs(world, library, list),
            TourList.SpawnPoints => world.Spawns.Select((spawn, i) => Spawn(world, spawn, i + 1)),
            TourList.Towns => Towns(world, library),
            _ => [],
        };
        var remaining = stops.OrderBy(s => s.Z).ThenBy(s => s.X).ThenBy(s => s.Name, StringComparer.Ordinal).ToList();
        var ordered = new List<TourStop>(remaining.Count);
        int x = 0, z = world.Size - 1;
        while (remaining.Count > 0)
        {
            int closest = 0;
            double bestDistance = DistanceSquared(remaining[0], x, z);
            for (int i = 1; i < remaining.Count; i++)
            {
                double distance = DistanceSquared(remaining[i], x, z);
                if (distance >= bestDistance) continue;
                closest = i;
                bestDistance = distance;
            }
            var stop = remaining[closest];
            ordered.Add(list == TourList.Towns ? stop with { Name = $"Town {ordered.Count + 1}" } : stop);
            remaining.RemoveAt(closest);
            (x, z) = (stop.X, stop.Z);
        }
        return ordered;
    }

    private static double DistanceSquared(TourStop stop, int x, int z)
    {
        double dx = (double)stop.X - x, dz = (double)stop.Z - z;
        return dx * dx + dz * dz;
    }

    private static IEnumerable<TourStop> Prefabs(World world, PrefabLibrary library, TourList list)
    {
        GridRect[]? occupied = null;
        foreach (var prefab in world.ShownPrefabs)
        {
            var info = library.Find(prefab.Name);
            bool include = list == TourList.Traders
                ? info?.IsTrader ?? prefab.Name.StartsWith("trader_", StringComparison.OrdinalIgnoreCase)
                : info is { IsTrader: false, HasDifficultyTier: true, DifficultyTier: 5 };
            if (!include) continue;

            var footprint = PrefabPlacer.Footprint(world, prefab, library);
            int x = footprint.X0 + (footprint.X1 - footprint.X0) / 2;
            int z = footprint.Z0 + (footprint.Z1 - footprint.Z0) / 2;
            // Stand on the ground just in front of the POI, looking at it. The picture camera's point is too far out:
            // other buildings can stand between it and the POI.
            occupied ??= ShownFootprints(world, library, streetTiles: false);
            int firstSide = info is null ? 0 : FrontSide[info.FrontDirection(prefab.Rotation)];
            var standing = ClearSide(world, footprint, x, z, PoiStandoff, occupied, firstSide) ?? PictureStanding(world, prefab, info);
            string tier = info is { HasDifficultyTier: true } ? $"Tier {info.DifficultyTier}" : "Unknown tier";
            yield return new TourStop(prefab.Name, $"{tier} | {Coordinates(world, x, z)}", x, z, standing)
            {
                CanTeleport = world.Height.Contains(standing.X, standing.Z),
            };
        }
    }

    /// <summary>How far in front of a POI's footprint the player stands, in metres.</summary>
    public const int PoiStandoff = 6;

    /// <summary>The <see cref="ClearSide"/> index for each prefab front (north, west, south, east).</summary>
    private static readonly int[] FrontSide = [2, 1, 0, 3];

    private static (int X, int Z, Facing? Facing) PictureStanding(World world, PrefabInstance prefab, PrefabInfo? info)
    {
        var picture = GameLinkPicture.ForPrefab(world, prefab, info);
        var (sx, sz) = picture.StandingPoint;
        return (world.WorldToGrid(sx), world.WorldToGrid(sz), picture.StandingFacing);
    }

    private static TourStop Spawn(World world, SpawnPoint spawn, int number)
    {
        int x = world.WorldToGrid((int)MathF.Floor(spawn.X));
        int z = world.WorldToGrid((int)MathF.Floor(spawn.Z));
        var facing = (Facing)((int)Math.Round(spawn.RotationY / 45) & 7);
        return new TourStop($"Spawn point {number}", Coordinates(world, x, z), x, z, (x, z, facing))
        {
            CanTeleport = world.Height.Contains(x, z),
        };
    }

    private static IEnumerable<TourStop> Towns(World world, PrefabLibrary library)
    {
        var tiles = new List<GridRect>();
        foreach (var prefab in world.ShownPrefabs)
            if (TownGroups.StreetTileFootprint(world, prefab, library.Find(prefab.Name)) is { } tile)
                tiles.Add(tile);
        if (tiles.Count == 0) yield break;
        var occupied = ShownFootprints(world, library, streetTiles: true);
        foreach (var town in TownGroups.Group(tiles))
        {
            var bounds = town.Aggregate(GridRect.Empty, (rect, tile) => rect.Union(tile));
            int x = bounds.X0 + (bounds.X1 - bounds.X0) / 2;
            int z = bounds.Z0 + (bounds.Z1 - bounds.Z0) / 2;
            var standing = ClearSide(world, bounds, x, z, distance: 1, occupied) ?? (X: x, Z: z, Facing: null);
            string detail = town.Count == 1 ? "1 street tile" : $"{town.Count} street tiles";
            yield return new TourStop("Town", detail, x, z, standing)
            {
                CanTeleport = world.Height.Contains(standing.X, standing.Z),
            };
        }
    }

    /// <summary>
    /// The footprints a standing cell must be outside of. POIs leave street tiles out: a town's POIs stand on them, and the
    /// street in front of a POI is a good place to stand.
    /// </summary>
    private static GridRect[] ShownFootprints(World world, PrefabLibrary library, bool streetTiles) =>
        world.ShownPrefabs
            .Where(prefab => streetTiles || TownGroups.StreetTileFootprint(world, prefab, library.Find(prefab.Name)) is null)
            .Select(prefab => PrefabPlacer.Footprint(world, prefab, library)).ToArray();

    private static bool IsClear(World world, int x, int z, GridRect[] occupied)
    {
        if (!TeleportList.IsDryCell(world, x, z)) return false;
        foreach (var rect in occupied)
            if (rect.Contains(x, z)) return false;
        return true;
    }

    private static (int X, int Z, Facing? Facing)? ClearSide(World world, GridRect bounds, int x, int z,
        int distance, GridRect[] occupied, int firstSide = 0)
    {
        (int X, int Z, Facing Facing)[] sides =
        [
            (x, bounds.Z0 - distance, Facing.N),
            (bounds.X0 - distance, z, Facing.E),
            (x, bounds.Z1 - 1 + distance, Facing.S),
            (bounds.X1 - 1 + distance, z, Facing.W),
        ];
        for (int i = 0; i < sides.Length; i++)
        {
            var side = sides[(firstSide + i) % sides.Length];
            if (IsClear(world, side.X, side.Z, occupied)) return side;
        }
        return null;
    }

    private static string Coordinates(World world, int x, int z)
    {
        var (wx, wz) = TeleportCommand.CoordinatesForCell(world, x, z) ?? (world.GridToWorld(x), world.GridToWorld(z));
        return WorldQuery.FormatGameCoordinates(wx, wz);
    }
}
