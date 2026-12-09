using System.Runtime.CompilerServices;

namespace MapEditor.Core.Ops;

/// <summary>Seeded 2D gradient noise with a hashed lattice and rotated, offset octaves.</summary>
internal readonly struct TerrainGradientNoise(int seed)
{
    private static readonly (float X, float Z)[] Gradients =
    [
        (1, 0), (0.9238795f, 0.3826834f), (0.7071068f, 0.7071068f), (0.3826834f, 0.9238795f),
        (0, 1), (-0.3826834f, 0.9238795f), (-0.7071068f, 0.7071068f), (-0.9238795f, 0.3826834f),
        (-1, 0), (-0.9238795f, -0.3826834f), (-0.7071068f, -0.7071068f), (-0.3826834f, -0.9238795f),
        (0, -1), (0.3826834f, -0.9238795f), (0.7071068f, -0.7071068f), (0.9238795f, -0.3826834f)
    ];

    private readonly uint _seed = unchecked((uint)seed * 0x9E3779B9u);

    public float Sample(float x, float z)
    {
        int ix = (int)MathF.Floor(x), iz = (int)MathF.Floor(z);
        float dx = x - ix, dz = z - iz;
        float u = Fade(dx), v = Fade(dz);
        uint hx = unchecked((uint)ix * 0x8DA6B343u), hz = unchecked((uint)iz * 0xD8163841u);
        uint nextX = unchecked(hx + 0x8DA6B343u), nextZ = unchecked(hz + 0xD8163841u);
        float a = float.Lerp(Dot(hx ^ hz ^ _seed, dx, dz), Dot(nextX ^ hz ^ _seed, dx - 1, dz), u);
        float b = float.Lerp(Dot(hx ^ nextZ ^ _seed, dx, dz - 1), Dot(nextX ^ nextZ ^ _seed, dx - 1, dz - 1), u);
        return 1.42f * float.Lerp(a, b, v);
    }

    public float Fbm(float x, float z, int octaves)
    {
        float sum = 0, weight = 1, totalWeight = 0;
        for (int i = 0; i < octaves; i++)
        {
            sum += weight * Sample(x, z);
            totalWeight += weight;
            weight *= 0.5f;
            (x, z) = NextOctave(x, z);
        }
        return sum / totalWeight;
    }

    // Rotate by the golden angle and increase the frequency by about two per octave.
    public static (float X, float Z) NextOctave(float x, float z) =>
        (-1.497724f * x - 1.371190f * z + 13.17f, 1.371190f * x - 1.497724f * z - 9.41f);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Dot(uint hash, float x, float z)
    {
        hash ^= hash >> 16;
        hash = unchecked(hash * 0x7FEB352Du);
        hash ^= hash >> 15;
        hash = unchecked(hash * 0x846CA68Bu);
        hash ^= hash >> 16;
        var g = Gradients[(int)(hash & 15)];
        return g.X * x + g.Z * z;
    }

    private static float Fade(float t) => t * t * t * (t * (6 * t - 15) + 10);
}
