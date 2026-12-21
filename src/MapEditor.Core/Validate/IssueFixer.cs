using System.Collections;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Validate;

/// <summary>Which known fix a Validate issue offers (#40).</summary>
public enum FixKind
{
    /// <summary>Level the road and ground beside <see cref="IssueFix.Prefab"/> to its ground, easing back into the road.</summary>
    LevelRoad,
    /// <summary>Move <see cref="IssueFix.Spawn"/> to the nearest dry ground inside the world.</summary>
    MoveSpawn,
    /// <summary>Raise dry ground above the distant water surface at <see cref="IssueFix.At"/>.</summary>
    RaiseGround,
}

/// <summary>A fix a Validate issue offers, with what it applies to.</summary>
public sealed record IssueFix(FixKind Kind, PrefabInstance? Prefab = null, SpawnPoint? Spawn = null, (int X, int Z)? At = null)
{
    // Record copies keep the validated values when Validate swaps in the live object reference.
    internal (string Name, Int3 Position, int Rotation)? ValidatedPrefab { get; } = PrefabKey(Prefab);
    internal (float X, float Y, float Z)? ValidatedSpawn { get; } = SpawnKey(Spawn);

    internal static (string Name, Int3 Position, int Rotation)? PrefabKey(PrefabInstance? prefab) =>
        prefab is null ? null : (prefab.Name, prefab.Position, prefab.Rotation);

    internal static (float X, float Y, float Z)? SpawnKey(SpawnPoint? spawn) =>
        spawn is null ? null : (spawn.X, spawn.Y, spawn.Z);

    /// <summary>The button's text.</summary>
    public string Label => Kind switch
    {
        FixKind.LevelRoad => "Level road",
        FixKind.RaiseGround => "Raise ground",
        _ => "Move spawn",
    };
}

/// <summary>
/// Applies the fixes Validate offers (#40), each in the caller's <see cref="EditSession"/> so it's one undo step. Only
/// fixes with one safe answer are offered: the rest need the author's judgement.
/// </summary>
public static class IssueFixer
{
    /// <summary>How far past the road's touch zone the levelled ground eases back to the road as it was, in metres.</summary>
    public const int RoadBlend = 20;

    /// <summary>How close to the world's edge a moved spawn may stand, in metres.</summary>
    public const int EdgeMargin = 8;

    /// <summary>How far to look for dry ground for a spawn, in metres.</summary>
    public const int SpawnSearch = 400;

    /// <summary>
    /// The fix with its live prefab or spawn, which undo and rollback replace with a copy: found by reference, current
    /// values or validated values, in that order. Null if it is gone.
    /// </summary>
    public static IssueFix? FindTarget(World world, IssueFix fix)
    {
        switch (fix.Kind)
        {
            case FixKind.LevelRoad:
                if (fix.Prefab is { } prefab && world.Prefabs.Contains(prefab)) return fix;
                var prefabKey = IssueFix.PrefabKey(fix.Prefab);
                var livePrefab = world.Prefabs.Find(p => IssueFix.PrefabKey(p) == prefabKey)
                    ?? world.Prefabs.Find(p => IssueFix.PrefabKey(p) == fix.ValidatedPrefab);
                return livePrefab is null ? null : fix with { Prefab = livePrefab };
            case FixKind.MoveSpawn:
                if (fix.Spawn is { } spawn && world.Spawns.Contains(spawn)) return fix;
                var spawnKey = IssueFix.SpawnKey(fix.Spawn);
                var liveSpawn = world.Spawns.Find(s => IssueFix.SpawnKey(s) == spawnKey)
                    ?? world.Spawns.Find(s => IssueFix.SpawnKey(s) == fix.ValidatedSpawn);
                return liveSpawn is null ? null : fix with { Spawn = liveSpawn };
            case FixKind.RaiseGround:
                return fix;
            default:
                return null;
        }
    }

    /// <summary>Applies <paramref name="fix"/>. Returns a status line for what it did, or null if it found nothing it could do.</summary>
    public static string? Apply(World world, PrefabLibrary library, IssueFix fix, EditSession session) => FindTarget(world, fix) switch
    {
        { Kind: FixKind.LevelRoad, Prefab: { } prefab } => LevelRoad(world, library, prefab, session),
        { Kind: FixKind.MoveSpawn, Spawn: { } spawn } => MoveSpawn(world, library, spawn, session),
        { Kind: FixKind.RaiseGround, At: { } at } => DistantWater.Raise(world, library, at.X, at.Z, session),
        _ => null,
    };

    /// <summary>
    /// Sets the ground, road included, within <see cref="PrefabPlacer.RoadTouch"/> m of the prefab to its ground, and
    /// blends it back into the land and the road over <see cref="RoadBlend"/> m, so the road climbs or drops to meet it.
    /// Does nothing for a bridge piece or a wreck on a bridge deck (#319): the road under the bridge stays where it is.
    /// </summary>
    private static string? LevelRoad(World world, PrefabLibrary library, PrefabInstance prefab, EditSession session)
    {
        if (library.Find(prefab.Name) is not { } info || info.IsBridge) return null;
        var cells = PrefabPlacer.Footprint(world, prefab, library);
        if (BridgeChecks.OnDeck(info, cells, BridgeChecks.BridgeCells(world, library))) return null;
        int ground = info.RoadLevelAbove(prefab.Position.Y);
        int touch = PrefabPlacer.RoadTouch + 1;
        var band = new GridRect(cells.X0 - touch, cells.Z0 - touch, cells.X1 + touch, cells.Z1 + touch).Clamp(world.Size, world.Size);
        PrefabPlacer.Flatten(world, band, ground, RoadBlend, session, spareRoads: false, library: library, ownTile: prefab);
        return $"Levelled the road and ground beside {prefab.Name} to {ground} m.";
    }

    /// <summary>Moves a spawn to the nearest dry cell inside the world that no prefab stands on, keeping its facing.</summary>
    private static string? MoveSpawn(World world, PrefabLibrary library, SpawnPoint spawn, EditSession session)
    {
        int lo = EdgeMargin, hi = world.Size - 1 - EdgeMargin;
        int sx = Math.Clamp(world.WorldToGrid((int)MathF.Floor(spawn.X)), lo, hi);
        int sz = Math.Clamp(world.WorldToGrid((int)MathF.Floor(spawn.Z)), lo, hi);

        // The cells the search can reach, and which of them a prefab stands on, found once (#284).
        int x0 = Math.Max(lo, sx - SpawnSearch), z0 = Math.Max(lo, sz - SpawnSearch);
        int x1 = Math.Min(hi, sx + SpawnSearch), z1 = Math.Min(hi, sz + SpawnSearch);
        int width = x1 - x0 + 1;
        var covered = CoveredCells(world, library, x0, z0, x1, z1);

        // Rings outward, nearest first within each ring.
        for (int r = 0; r <= SpawnSearch; r++)
        {
            (int X, int Z)? best = null;
            int bestD = int.MaxValue;
            for (int dz = -r; dz <= r; dz++)
            {
                // Only the cells on the ring: its whole first and last rows, and the two ends of the rows between.
                int step = Math.Abs(dz) == r ? 1 : 2 * r;
                for (int dx = -r; dx <= r; dx += step)
                {
                    int x = sx + dx, z = sz + dz;
                    if (x < lo || z < lo || x > hi || z > hi || dx * dx + dz * dz >= bestD) continue;
                    if (!IsDry(world, x, z) || covered[(z - z0) * width + x - x0]) continue;
                    best = (x, z);
                    bestD = dx * dx + dz * dz;
                }
            }
            if (best is { } at)
            {
                SpawnHelper.Move(world, spawn, at.X, at.Z, session);
                return $"Moved the spawn to {spawn.X:0}, {spawn.Z:0}.";
            }
        }
        return null;
    }

    /// <summary>
    /// Which grid cells from (<paramref name="x0"/>, <paramref name="z0"/>) to (<paramref name="x1"/>, <paramref name="z1"/>),
    /// inclusive, a shown prefab stands on, row by row: the cells <see cref="WorldQuery.PrefabAt"/> finds a prefab at.
    /// </summary>
    internal static BitArray CoveredCells(World world, PrefabLibrary library, int x0, int z0, int x1, int z1)
    {
        int width = x1 - x0 + 1;
        var covered = new BitArray(width * (z1 - z0 + 1));
        foreach (var p in world.ShownPrefabs)
        {
            var (fx, fz) = library.Find(p.Name)?.Footprint(p.Rotation) ?? (1, 1);
            int px = world.WorldToGrid(p.Position.X), pz = world.WorldToGrid(p.Position.Z);
            int ax = Math.Max(x0, px), bx = Math.Min(x1, px + fx - 1);
            int az = Math.Max(z0, pz), bz = Math.Min(z1, pz + fz - 1);
            if (ax > bx) continue;
            for (int z = az; z <= bz; z++)
            {
                int row = (z - z0) * width - x0;
                for (int x = ax; x <= bx; x++) covered[row + x] = true;
            }
        }
        return covered;
    }

    private static bool IsDry(World world, int x, int z) =>
        world.Water?[x, z] is not (> 0 and var w) || World.HeightToMetres(world.Height[x, z]) > w + 0.5f;
}
