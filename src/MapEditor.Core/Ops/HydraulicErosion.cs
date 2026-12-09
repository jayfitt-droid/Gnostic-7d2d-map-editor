using System.Numerics;
using System.Runtime.CompilerServices;
using MapEditor.Core.Edit;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <summary>Routes short-lived droplets over the continuous surface between height samples.</summary>
internal static class HydraulicErosion
{
    private const int Tile = 192;
    private const int DabTile = 80;
    private const int Lifetime = 64;
    private const int DabLifetime = 24;
    private const float Travel = 1.35f;
    private const float Inertia = 0.48f;
    private const float FlatDepositDepth = 0.08f;

    // Includes the cells read by bilinear sampling and the radius of an erosion cut.
    internal static int Reach(bool dab) => (int)MathF.Ceiling((dab ? DabLifetime : Lifetime) * Travel) + 3;

    internal static void Run(float[] ground, byte[]? kind, int stride, Grid<ushort> source, GridRect area, float strength, int seed,
        bool dab, float floor, ParallelOptions options, IProgress<double>? progress)
    {
        int width = area.X1 - area.X0, height = area.Z1 - area.Z0;
        if (width < 3 || height < 3) return;
        int tileSize = dab ? DabTile : Tile;
        int firstX = area.X0 / tileSize, firstZ = area.Z0 / tileSize;
        int columns = (area.X1 - 1) / tileSize - firstX + 1;
        int rows = (area.Z1 - 1) / tileSize - firstZ + 1;
        int lifetime = dab ? DabLifetime : Lifetime;
        int showers = dab ? 1 : 3;
        float density = strength * (dab ? 0.20f : 1.8f) / showers;

        // Same-phase tiles are a full tile apart, more than twice the longest possible reach
        // even for the smaller dab tiles. They cannot read or write each other's working cells.
        for (int shower = 0; shower < showers; shower++)
        for (int phase = 0; phase < 4; phase++)
        {
            int colour = phase ^ shower;
            int startX = (colour & 1) ^ (firstX & 1);
            int startZ = (colour >> 1) ^ (firstZ & 1);
            int phaseColumns = (columns + 1 - startX) / 2;
            int phaseRows = (rows + 1 - startZ) / 2;
            int count = phaseColumns * phaseRows;
            int showerSeed = unchecked(seed + shower * (int)0x9e3779b9);
            if (count > 1)
                Parallel.For(0, count, options, Rain);
            else if (count == 1)
                Rain(0);
            progress?.Report(0.18 + 0.57 * (shower * 4 + phase + 1) / (showers * 4));

            void Rain(int tile)
            {
                int tx = firstX + startX + 2 * (tile % phaseColumns);
                int tz = firstZ + startZ + 2 * (tile / phaseColumns);
                int x0 = Math.Max(1, tx * tileSize - area.X0);
                int z0 = Math.Max(1, tz * tileSize - area.Z0);
                int dx = Math.Min(width - 2, (tx + 1) * tileSize - area.X0) - x0;
                int dz = Math.Min(height - 2, (tz + 1) * tileSize - area.Z0) - z0;
                if (dx <= 0 || dz <= 0) return;
                uint random = Hash(showerSeed, tx, tz);
                int drops = (int)(density * dx * dz + Next(ref random));
                for (int i = 0; i < drops; i++)
                {
                    if ((i & 127) == 0) options.CancellationToken.ThrowIfCancellationRequested();
                    var start = new Vector2(x0 + dx * Next(ref random), z0 + dz * Next(ref random));
                    Trail(ground, kind, stride, width, height, source, area.X0, area.Z0, lifetime, start, floor);
                }
            }
        }
    }

    private static void Trail(float[] ground, byte[]? kind, int stride, int width, int height,
        Grid<ushort> source, int areaX, int areaZ, int lifetime, Vector2 position, float floor)
    {
        Vector2 direction = default;
        float speedSquared = 0.25f, water = 1, sediment = 0;
        for (int age = 0; age < lifetime; age++)
        {
            int x = (int)position.X, z = (int)position.Y;
            int i = z * stride + x;
            int cell = Erosion.KindAt(kind, i);
            if (cell == Erosion.Wet) return;

            float fx = position.X - x, fz = position.Y - z;
            float topLeft = ground[i], topRight = ground[i + 1];
            float bottomLeft = ground[i + stride], bottomRight = ground[i + stride + 1];
            float top = float.Lerp(topLeft, topRight, fx), bottom = float.Lerp(bottomLeft, bottomRight, fx);
            float h = float.Lerp(top, bottom, fz);
            var downhill = new Vector2(float.Lerp(topLeft - topRight, bottomLeft - bottomRight, fz), top - bottom);
            direction = Inertia * direction + (1 - Inertia) * downhill;
            float lengthSquared = direction.LengthSquared();
            if (lengthSquared < 0.000004f) return;
            direction /= MathF.Sqrt(lengthSquared);
            Vector2 next = position + direction * Travel;
            if (next.X < 1 || next.Y < 1 || next.X >= width - 2 || next.Y >= height - 2) return;

            int nx = (int)next.X, nz = (int)next.Y, ni = nz * stride + nx;
            if (kind is not null && (Erosion.KindAt(kind, ni) == Erosion.Wet ||
                Erosion.KindAt(kind, (int)((position.Y + next.Y) * 0.5f) * stride + (int)((position.X + next.X) * 0.5f)) == Erosion.Wet))
                return;
            float drop = h - Sample(ground, stride, ni, next.X - nx, next.Y - nz);
            if (cell == 0)
            {
                float capacity = 4.0f * Math.Max(drop / Travel, 0) * MathF.Sqrt(speedSquared) * water;
                if (sediment > capacity)
                {
                    // Shed sediment gradually when slowing. Uphill deposits fit within the rise.
                    float room = drop < 0 ? Math.Min(-drop, sediment) : sediment - capacity;
                    float deposit = Math.Min(0.14f, room * 0.12f);
                    sediment -= Deposit(ground, kind, i, stride, fx, fz, deposit, source, areaX + x, areaZ + z);
                }
                else if (drop > 0)
                {
                    // A single drop has limited contact with the bed, even at a steep step.
                    float cut = Math.Min(1.2f, Math.Min(2.2f * drop, (capacity - sediment) * 0.42f));
                    int cx = (int)(position.X + 0.5f), cz = (int)(position.Y + 0.5f);
                    int origin = (areaZ + cz) * source.Width + areaX + cx;
                    sediment += Cut(ground, kind, cz * stride + cx, stride, position.X - cx, position.Y - cz, cut,
                        source, origin, floor);
                }
            }
            else sediment = 0;

            speedSquared = Math.Clamp(0.86f * speedSquared + 3.3f * drop, 0.12f, 16);
            water *= 0.969f;
            // Stopped droplets leave their remaining load suspended. Piling it onto the last
            // cell would produce mounds in depressions and at the edge of the simulation.
            if (drop < 0 && speedSquared <= 0.12f) return;
            position = next;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Sample(float[] ground, int stride, int i, float x, float z) =>
        float.Lerp(float.Lerp(ground[i], ground[i + 1], x), float.Lerp(ground[i + stride], ground[i + stride + 1], x), z);

    private static float SpillHeight(Grid<ushort> source, int x, int z)
    {
        // Use the pre-storm surface to identify closed ground. Deposits cannot raise the
        // rim and create new room for more sediment. Open slopes can spread a fan.
        const int reach = 3;
        int width = source.Width;
        // A bilinear corner is always at least one cell in from the edge.
        var raw = source.Data;
        int i = z * width + x;
        ushort height = raw[i];
        ushort nearby = Math.Min(Math.Min(raw[i - 1], raw[i + 1]), Math.Min(raw[i - width], raw[i + width]));
        int left = Math.Min(reach, x), right = Math.Min(reach, width - 1 - x);
        int north = Math.Min(reach, z) * width, south = Math.Min(reach, source.Height - 1 - z) * width;
        ushort lowest = Math.Min(Math.Min(raw[i - left], raw[i + right]), Math.Min(raw[i - north], raw[i + south]));
        lowest = Math.Min(lowest, Math.Min(Math.Min(raw[i - north - left], raw[i - north + right]),
            Math.Min(raw[i + south - left], raw[i + south + right])));

        if (nearby > height)
        {
            nearby = Math.Min(nearby, Math.Min(Math.Min(raw[i - width - 1], raw[i - width + 1]),
                Math.Min(raw[i + width - 1], raw[i + width + 1])));
            if (nearby > height)
            {
                // A lower sample beyond a closed rim cannot take the sediment.
                int rim = lowest < height ? nearby : Math.Min(nearby, lowest);
                return World.HeightToMetres((ushort)Math.Max(height, rim - 1));
            }
        }
        if (lowest < height) return 255;
        if (lowest == height && nearby == height) return World.HeightToMetres(height) + FlatDepositDepth;
        return World.HeightToMetres((ushort)Math.Max(height, lowest - 1));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static float Deposit(float[] ground, byte[]? kind, int i, int stride, float x, float z, float amount,
        Grid<ushort> source, int gx, int gz)
    {
        float top = amount * (1 - z), bottom = amount * z;
        return Raise(ground, kind, i, top * (1 - x), source, gx, gz)
            + Raise(ground, kind, i + 1, top * x, source, gx + 1, gz)
            + Raise(ground, kind, i + stride, bottom * (1 - x), source, gx, gz + 1)
            + Raise(ground, kind, i + stride + 1, bottom * x, source, gx + 1, gz + 1);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Raise(float[] ground, byte[]? kind, int i, float amount, Grid<ushort> source, int x, int z)
    {
        if (Erosion.KindAt(kind, i) != 0) return 0;
        amount = Math.Clamp(SpillHeight(source, x, z) - ground[i], 0, amount);
        ground[i] += amount;
        return amount;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Cut(float[] ground, byte[]? kind, int i, int stride, float x, float z, float amount,
        Grid<ushort> source, int origin, float floor)
    {
        // Quadratic weights follow the sub-cell position continuously across the sample grid.
        // Spreading the cut gives neighbouring droplets a gradient into the same channel.
        float left = 0.5f * (0.5f - x) * (0.5f - x), right = 0.5f * (0.5f + x) * (0.5f + x);
        float centre = 1 - left - right;
        float top = amount * 0.5f * (0.5f - z) * (0.5f - z), bottom = amount * 0.5f * (0.5f + z) * (0.5f + z);
        float middle = amount - top - bottom;
        int north = i - stride, south = i + stride;
        int sourceNorth = origin - source.Width, sourceSouth = origin + source.Width;
        return Lower(ground, kind, i, middle * centre, source.Data, origin, floor)
            + Lower(ground, kind, i - 1, middle * left, source.Data, origin - 1, floor)
            + Lower(ground, kind, i + 1, middle * right, source.Data, origin + 1, floor)
            + Lower(ground, kind, north, top * centre, source.Data, sourceNorth, floor)
            + Lower(ground, kind, north - 1, top * left, source.Data, sourceNorth - 1, floor)
            + Lower(ground, kind, north + 1, top * right, source.Data, sourceNorth + 1, floor)
            + Lower(ground, kind, south, bottom * centre, source.Data, sourceSouth, floor)
            + Lower(ground, kind, south - 1, bottom * left, source.Data, sourceSouth - 1, floor)
            + Lower(ground, kind, south + 1, bottom * right, source.Data, sourceSouth + 1, floor);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Lower(float[] ground, byte[]? kind, int i, float amount, ushort[] source, int origin, float floor)
    {
        if (Erosion.KindAt(kind, i) != 0) return 0;
        float height = ground[i];
        if (height - amount < floor)
            amount = Math.Min(amount, height - Math.Min(floor, World.HeightToMetres(source[origin])));
        ground[i] -= amount;
        return amount;
    }

    private static uint Hash(int seed, int x, int z)
    {
        uint value = unchecked((uint)seed ^ (uint)x * 0x9e3779b9 ^ (uint)z * 0x85ebca6b);
        value = (value ^ (value >> 16)) * 0x7feb352d;
        value = (value ^ (value >> 15)) * 0x846ca68b;
        return (value ^ (value >> 16)) | 1;
    }

    private static float Next(ref uint state)
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return (state >> 8) * (1f / (1 << 24));
    }
}
