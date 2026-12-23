namespace MapEditor.Core.Ops;

/// <summary>Squared Euclidean distance to the nearest marked cell in a rectangular raster.</summary>
internal static class SiteDistance
{
    // Larger than any squared distance we need, even across a 16k world.
    private const int Far = 1 << 30;

    public static int[] Measure(byte[] mask, int width, int height, byte target, int[]? buffer = null)
    {
        var result = buffer ?? new int[mask.Length];
        for (int z = 0; z < height; z++)
        {
            int start = z * width, last = -1;
            for (int x = 0; x < width; x++)
            {
                if (mask[start + x] == target) last = x;
                int d = x - last;
                result[start + x] = last < 0 ? Far : d * d;
            }
            last = width;
            for (int x = width - 1; x >= 0; x--)
            {
                if (mask[start + x] == target) last = x;
                int d = last - x;
                if (last < width) result[start + x] = Math.Min(result[start + x], d * d);
            }
        }

        var costs = new int[height];
        var sites = new int[height];
        var starts = new int[height];
        for (int x = 0; x < width; x++)
        {
            // Lower envelope of the parabolas cost + (z - site)^2, in increasing site order.
            int count = 0;
            for (int z = 0; z < height; z++)
            {
                int cost = result[z * width + x];
                if (cost == Far) continue;
                costs[z] = cost;
                int first = 0;
                while (count > 0)
                {
                    int p = sites[count - 1];
                    int numerator = cost - costs[p] + (z - p) * (z + p);
                    int denominator = 2 * (z - p);
                    first = numerator / denominator + (numerator % denominator > 0 ? 1 : 0);
                    if (first > starts[count - 1]) break;
                    count--;
                }
                if (first >= height && count > 0) continue;
                starts[count] = count == 0 ? 0 : first;
                sites[count++] = z;
            }
            if (count == 0) continue;
            int active = 0;
            for (int z = 0; z < height; z++)
            {
                if (active + 1 < count && starts[active + 1] <= z) active++;
                int p = sites[active], d = z - p;
                result[z * width + x] = costs[p] + d * d;
            }
        }
        return result;
    }
}
