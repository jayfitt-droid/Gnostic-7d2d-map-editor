using System.Collections;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;

using MapEditor.Core.Ops;

namespace MapEditor.Core.Validate;

/// <summary>Finds and raises dry ground that the game's distant water surface covers (#525).</summary>
public static class DistantWater
{
    /// <summary>The side of a water chunk, in metres.</summary>
    public const int ChunkSize = 16;

    /// <summary>How far above a chunk's water level the distant surface lies, in metres.</summary>
    public const float SurfaceAbove = 0.77f;

    /// <summary>How far from wet ground a low dry cell can be part of the shore, in metres.</summary>
    public const int ShoreReach = 2;

    /// <summary>How far above the distant surface to raise low ground, in metres.</summary>
    public const float Clearance = 0.2f;

    /// <summary>How far the fix slopes back to the surrounding ground, in metres.</summary>
    public const int Blend = 12;

    /// <summary>The deepest grid cell of a low area and its depth below its chunk's surface, in metres.</summary>
    public readonly record struct Spot(int X, int Z, float Depth);

    /// <summary>Finds low areas that extend below the water level beyond the shore strip.</summary>
    public static List<Spot> Find(World world, PrefabLibrary library)
    {
        var spots = new List<Spot>();
        if (world.Water is not { } water || (library.Count == 0 && world.Prefabs.Count > 0)) return spots;

        var chunks = new ChunkLevels(world, water);
        BitArray? visited = null;
        BitArray? covered = null;
        var pending = new Queue<int>();
        for (int cz = 0; cz < chunks.Across; cz++)
            for (int cx = 0; cx < chunks.Across; cx++)
            {
                byte level = chunks[cx, cz];
                if (level == 0) continue;
                int x0 = cx * ChunkSize - chunks.Offset, z0 = cz * ChunkSize - chunks.Offset;
                var bounds = new GridRect(x0, z0, x0 + ChunkSize, z0 + ChunkSize).Clamp(world.Size, world.Size);
                for (int z = bounds.Z0; z < bounds.Z1; z++)
                    for (int x = bounds.X0; x < bounds.X1; x++)
                    {
                        int cell = z * world.Size + x;
                        // Start a search only at a cell that is enough to list the whole area.
                        if (visited?[cell] == true || LowDepth(world, level, covered, x, z) <= 0) continue;
                        if (NearWetGround(world, x, z)) continue;
                        if (covered is null && world.ShownPrefabs.Count > 0)
                        {
                            covered = IssueFixer.CoveredCells(world, library, 0, 0, world.Size - 1, world.Size - 1);
                            if (covered[cell]) continue;
                        }
                        visited ??= new BitArray(world.Height.Data.Length);
                        spots.Add(WalkArea(world, chunks, covered, x, z, visited, pending));
                    }
            }
        return spots;
    }

    /// <summary>Raises the current low area at a grid cell and blends its edges in the caller's edit session.</summary>
    public static string? Raise(World world, PrefabLibrary library, int x, int z, EditSession session)
    {
        if (world.Water is not { } water || !world.Height.Contains(x, z)
            || (library.Count == 0 && world.Prefabs.Count > 0)) return null;
        var chunks = new ChunkLevels(world, water);
        if (LowDepth(world, chunks.At(x, z), null, x, z) <= 0) return null;

        int size = world.Size;
        var sites = PlacedGroupSites.Read(world, library);
        if (sites.Contains(x, z)) return "The dry ground is on a placed POI group. Move or ungroup the group before raising the ground.";
        var covered = world.ShownPrefabs.Count == 0 ? null : IssueFixer.CoveredCells(world, library, 0, 0, size - 1, size - 1);
        if (covered?[z * size + x] == true) return null;

        var inArea = new BitArray(world.Height.Data.Length);
        var cells = new List<int>();
        WalkArea(world, chunks, covered, x, z, inArea, new Queue<int>(), cells);

        var rect = GridRect.Empty;
        foreach (int cell in cells)
        {
            int ax = cell % size, az = cell / size;
            rect = rect.Union(new GridRect(ax, az, ax + 1, az + 1));
        }
        rect = new GridRect(rect.X0 - Blend, rect.Z0 - Blend, rect.X1 + Blend, rect.Z1 + Blend).Clamp(size, size);
        int width = rect.X1 - rect.X0;
        var edits = new ushort[width * (rect.Z1 - rect.Z0)];

        int LocalIndex(int ax, int az) => (az - rect.Z0) * width + ax - rect.X0;
        bool IsSource(int ax, int az) => rect.Contains(ax, az) && inArea[az * size + ax];

        foreach (int cell in cells)
        {
            int ax = cell % size, az = cell / size;
            byte level = chunks.At(ax, az);
            edits[LocalIndex(ax, az)] = World.MetresToHeight(Target(level));

            // If all four neighbours are sources, at least one is closer to any cell outside the area.
            if (IsSource(ax - 1, az) && IsSource(ax + 1, az) && IsSource(ax, az - 1) && IsSource(ax, az + 1)) continue;
            for (int bz = Math.Max(rect.Z0, az - Blend + 1); bz < Math.Min(rect.Z1, az + Blend); bz++)
                for (int bx = Math.Max(rect.X0, ax - Blend + 1); bx < Math.Min(rect.X1, ax + Blend); bx++)
                {
                    int dx = bx - ax, dz = bz - az, distanceSq = dx * dx + dz * dz;
                    if (distanceSq >= Blend * Blend || inArea[bz * size + bx]) continue;
                    // Outside the area, store the nearest source's distance and level. For a tie use the higher level.
                    ushort source = (ushort)(((Blend * Blend - distanceSq) << 8) | level);
                    int i = LocalIndex(bx, bz);
                    edits[i] = Math.Max(edits[i], source);
                }
        }

        // Turn the blend distances into heights and find the exact bounds before touching the grid.
        var changed = GridRect.Empty;
        for (int az = rect.Z0; az < rect.Z1; az++)
            for (int ax = rect.X0; ax < rect.X1; ax++)
            {
                int i = LocalIndex(ax, az);
                if (edits[i] == 0 || sites.Contains(ax, az)) { edits[i] = 0; continue; }
                ushort current = world.Height[ax, az];
                if (!inArea[az * size + ax])
                {
                    if (!IsProtected(world, covered, ax, az) && !WetGround.At(world, ax, az))
                    {
                        float t = MathF.Sqrt(Blend * Blend - (edits[i] >> 8)) / Blend;
                        float smooth = t * t * (3 - 2 * t);
                        float ground = World.HeightToMetres(current);
                        edits[i] = World.MetresToHeight(float.Lerp(Target((byte)edits[i]), ground, smooth));
                    }
                    else edits[i] = 0;
                }
                if (edits[i] <= current) edits[i] = 0;
                else changed = changed.Union(new GridRect(ax, az, ax + 1, az + 1));
            }

        if (changed.IsEmpty) return null;
        session.Touch(world.Height, changed);
        for (int az = changed.Z0; az < changed.Z1; az++)
            for (int ax = changed.X0; ax < changed.X1; ax++)
                if (edits[LocalIndex(ax, az)] is > 0 and var height)
                    world.Height[ax, az] = height;

        return $"Raised the dry ground at {world.GridToWorld(x)}, {world.GridToWorld(z)} above the water's distant surface.";
    }

    private static float Target(byte level) => level + SurfaceAbove + Clearance;

    private static bool IsProtected(World world, BitArray? covered, int x, int z) =>
        RoadPaint.IsRoad(world.Roads?[x, z] ?? 0) || covered?[z * world.Size + x] == true;

    private static float LowDepth(World world, byte level, BitArray? covered, int x, int z)
    {
        if (level == 0) return 0;
        float ground = World.HeightToMetres(world.Height[x, z]);
        return ground < level && !WetGround.At(world, x, z) && !IsProtected(world, covered, x, z)
            ? level + SurfaceAbove - ground : 0;
    }

    private static bool NearWetGround(World world, int x, int z)
    {
        for (int dz = -ShoreReach; dz <= ShoreReach; dz++)
            for (int dx = -ShoreReach; dx <= ShoreReach; dx++)
                if (dx * dx + dz * dz <= ShoreReach * ShoreReach && world.Height.Contains(x + dx, z + dz)
                    && WetGround.At(world, x + dx, z + dz)) return true;
        return false;
    }

    private static Spot WalkArea(World world, ChunkLevels chunks, BitArray? covered, int x, int z, BitArray visited, Queue<int> pending,
        List<int>? cells = null)
    {
        int size = world.Size;
        int start = z * size + x;
        var deepest = new Spot(x, z, LowDepth(world, chunks.At(x, z), covered, x, z));
        visited[start] = true;
        pending.Enqueue(start);
        while (pending.TryDequeue(out int cell))
        {
            cells?.Add(cell);
            int ax = cell % size, az = cell / size;
            for (int nz = Math.Max(0, az - 1); nz <= Math.Min(size - 1, az + 1); nz++)
                for (int nx = Math.Max(0, ax - 1); nx <= Math.Min(size - 1, ax + 1); nx++)
                {
                    int next = nz * size + nx;
                    if (visited[next] || LowDepth(world, chunks.At(nx, nz), covered, nx, nz) is not (> 0 and var depth)) continue;
                    if (depth > deepest.Depth) deepest = new Spot(nx, nz, depth);
                    visited[next] = true;
                    pending.Enqueue(next);
                }
        }
        return deepest;
    }

    private sealed class ChunkLevels
    {
        private readonly byte[] _levels;
        public int Across { get; }
        public int Offset { get; }

        public ChunkLevels(World world, Grid<byte> water)
        {
            // Count from the start of the chunk containing grid 0, so divisions use non-negative coordinates.
            // Chunk borders still fall at multiples of 16 in world coordinates, including west and south of 0.
            Offset = (ChunkSize - world.Size / 2 % ChunkSize) % ChunkSize;
            Across = (world.Size + Offset + ChunkSize - 1) / ChunkSize;
            _levels = new byte[Across * Across];
            for (int z = 0; z < world.Size; z++)
            {
                var row = water.Row(z);
                int chunkRow = (z + Offset) / ChunkSize * Across;
                for (int x = 0; x < row.Length; x++)
                {
                    byte level = row[x];
                    if (level == 0) continue;
                    int chunk = chunkRow + (x + Offset) / ChunkSize;
                    if (level > _levels[chunk] && WetGround.At(world, x, z)) _levels[chunk] = level;
                }
            }
        }

        public byte this[int cx, int cz] => _levels[cz * Across + cx];
        public byte At(int x, int z) => this[(x + Offset) / ChunkSize, (z + Offset) / ChunkSize];
    }
}
