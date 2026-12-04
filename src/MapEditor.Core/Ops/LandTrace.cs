namespace MapEditor.Core.Ops;

/// <summary>Top-down, straight-alpha BGRA image data.</summary>
public sealed record TracePixels(int Width, int Height, byte[] Bgra);

/// <summary>The picture feature used to distinguish land from water.</summary>
public enum TraceKind { Transparency, Brightness, Outline, Colour, Photo, Heightmap }

/// <summary>Picture classification and world-cell cleanup settings.</summary>
public sealed record TraceOptions
{
    public TraceKind Kind { get; init; }
    public int Tolerance { get; init; } = 50;
    /// <summary>Sea level as a percentage of full brightness, from 0 to 100.</summary>
    public int SeaLevel { get; init; } = 50;
    /// <summary>Treats all ground below sea level as water in a heightmap.</summary>
    public bool KeepInlandLakes { get; init; }
    public int CleanUp { get; init; } = 30;
    public int Smooth { get; init; } = 20;
    public bool Invert { get; init; }
    /// <summary>The sea colour as packed RGB (0xRRGGBB).</summary>
    public uint? SeaColour { get; init; }
    /// <summary>Clicked points as fractions of the picture's width and height, from its top-left corner.</summary>
    public IReadOnlyList<(double X, double Y)> Flips { get; init; } = [];
}

/// <summary>Classifies a guide picture and projects it onto the land drawing grid.</summary>
public static class LandTrace
{
    /// <summary>Guesses the picture type from transparency and colour saturation.</summary>
    public static TraceKind Guess(TracePixels pixels)
    {
        int transparent = 0;
        long saturation = 0;
        var bgra = pixels.Bgra;
        for (int i = 0; i < bgra.Length; i += 4)
        {
            if (bgra[i + 3] < 128)
            {
                transparent++;
                continue;
            }
            int max = Math.Max(bgra[i], Math.Max(bgra[i + 1], bgra[i + 2]));
            int min = Math.Min(bgra[i], Math.Min(bgra[i + 1], bgra[i + 2]));
            if (max > 0) saturation += (max - min) * 255 / max;
        }
        // Prefer transparency above 2% coverage, then colour above 20% mean HSV saturation.
        int count = bgra.Length / 4;
        if (transparent * 50L > count) return TraceKind.Transparency;
        return saturation > 51L * (count - transparent) ? TraceKind.Colour : TraceKind.Brightness;
    }

    /// <summary>Suggests a sea level from the heightmap's Otsu threshold, as a percentage from 1 to 99.</summary>
    public static int SuggestSeaLevel(TracePixels pixels) =>
        Math.Clamp((Otsu(Luminance(pixels, background: 0)) * 100 + 127) / 255, 1, 99);

    /// <summary>Finds land in picture pixels before world-cell smoothing and cleanup.</summary>
    public static bool[] Run(TracePixels pixels, TraceOptions options)
    {
        int tolerance = Math.Clamp(options.Tolerance, 0, 100);
        int width = pixels.Width, height = pixels.Height;
        if (width <= 0 || height <= 0) return [];
        var land = new bool[width * height];
        switch (options.Kind)
        {
            case TraceKind.Transparency:
                int alpha = Math.Max(1, (tolerance * 255 + 50) / 100);
                for (int i = 0; i < land.Length; i++) land[i] = pixels.Bgra[i * 4 + 3] >= alpha;
                break;
            case TraceKind.Colour:
                FindByColour(pixels, land, tolerance, options.SeaColour ?? BorderColour(pixels));
                break;
            case TraceKind.Heightmap:
                var heights = Luminance(pixels, background: 0);
                // Round the sea level to the nearest byte. Pixels at that height are land.
                int seaHeight = (Math.Clamp(options.SeaLevel, 0, 100) * 255 + 50) / 100;
                for (int i = 0; i < land.Length; i++) land[i] = heights[i] >= seaHeight;
                if (!options.KeepInlandLakes) FillInlandWater(land, width, height);
                break;
            default:
                var light = Luminance(pixels);
                if (options.Kind == TraceKind.Photo)
                    light = EvenLighting(light, width, height);
                int threshold = Otsu(light);
                // Evened paper sits near white, so a blank photo would otherwise split its paper in two.
                if (options.Kind == TraceKind.Photo) threshold = Math.Min(threshold, 224);
                if (options.Kind != TraceKind.Outline)
                    threshold += (tolerance - 50) * (tolerance < 50 ? threshold : 256 - threshold) / 50;
                for (int i = 0; i < land.Length; i++) land[i] = light[i] < threshold;
                if (options.Kind == TraceKind.Outline)
                    land = FillOutline(land, width, height, (tolerance * Math.Clamp(Math.Max(width, height) / 64, 4, 32)) / 100);
                break;
        }
        if (options.Invert)
            for (int i = 0; i < land.Length; i++) land[i] = !land[i];
        return land;
    }

    /// <summary>Reads the colour at a picture pixel over white as packed RGB.</summary>
    public static uint ColourAt(TracePixels pixels, int x, int y)
    {
        int i = (x + y * pixels.Width) * 4;
        var (blue, green, red) = Blend(pixels.Bgra, i);
        return (uint)(blue | green << 8 | red << 16);
    }

    private static (int Blue, int Green, int Red) Blend(byte[] bgra, int i, int background = 255)
    {
        int alpha = bgra[i + 3], behind = background * (255 - alpha);
        return ((bgra[i] * alpha + behind) / 255, (bgra[i + 1] * alpha + behind) / 255,
            (bgra[i + 2] * alpha + behind) / 255);
    }

    private static uint BorderColour(TracePixels pixels)
    {
        var counts = new Dictionary<uint, int>();
        uint common = 0;
        int highest = 0;
        for (int x = 0; x < pixels.Width; x++)
        {
            Count(x, 0);
            if (pixels.Height > 1) Count(x, pixels.Height - 1);
        }
        for (int y = 1; y < pixels.Height - 1; y++)
        {
            Count(0, y);
            if (pixels.Width > 1) Count(pixels.Width - 1, y);
        }
        return common;

        void Count(int x, int y)
        {
            uint colour = ColourAt(pixels, x, y);
            int count = counts[colour] = counts.GetValueOrDefault(colour) + 1;
            if (count <= highest) return;
            (common, highest) = (colour, count);
        }
    }

    private static void FindByColour(TracePixels pixels, bool[] land, int tolerance, uint seaColour)
    {
        int blue = (int)(seaColour & 255), green = (int)(seaColour >> 8 & 255), red = (int)(seaColour >> 16 & 255);
        // Use a curved slider so small tolerances can distinguish similar map colours.
        double distance = 255 * Math.Sqrt(3) * tolerance * tolerance / 10000;
        double squared = distance * distance;
        for (int i = 0; i < land.Length; i++)
        {
            var (b, g, r) = Blend(pixels.Bgra, i * 4);
            b -= blue;
            g -= green;
            r -= red;
            land[i] = b * b + g * g + r * r > squared;
        }
    }

    private static byte[] Luminance(TracePixels pixels, int background = 255)
    {
        var light = new byte[pixels.Width * pixels.Height];
        for (int i = 0; i < light.Length; i++)
        {
            var (blue, green, red) = Blend(pixels.Bgra, i * 4, background);
            light[i] = (byte)((29 * blue + 150 * green + 77 * red + 128) >> 8);
        }
        return light;
    }

    private static int Otsu(byte[] light)
    {
        Span<int> histogram = stackalloc int[256];
        histogram.Clear();
        long sum = 0;
        foreach (byte value in light)
        {
            histogram[value]++;
            sum += value;
        }
        long darkSum = 0;
        int darkCount = 0, firstBest = 0, lastBest = 0;
        double best = 0;
        for (int t = 0; t < 255; t++)
        {
            darkCount += histogram[t];
            darkSum += (long)t * histogram[t];
            int brightCount = light.Length - darkCount;
            if (darkCount == 0 || brightCount == 0) continue;
            double difference = (double)darkSum / darkCount - (double)(sum - darkSum) / brightCount;
            double variance = (double)darkCount * brightCount * difference * difference;
            if (variance > best)
            {
                best = variance;
                firstBest = t;
            }
            if (variance == best) lastBest = t;
        }
        return best > 0 ? (firstBest + lastBest) / 2 + 1 : 128;
    }

    private static byte[] EvenLighting(byte[] light, int width, int height)
    {
        var corrected = new byte[light.Length];
        var paper = light;
        double xScale = 2.0 / Math.Max(1, width - 1);
        double yScale = 2.0 / Math.Max(1, height - 1);
        for (int pass = 0; pass < 2; pass++)
        {
            // Classify paper again after the first correction, but always fit the original light.
            double[]? fit = FitPaper(light, paper, width, height, xScale, yScale);
            if (fit is null) break;
            for (int y = 0; y < height; y++)
            {
                double v = y * yScale - 1;
                double constant = fit[0] + v * (fit[2] + v * fit[5]);
                double linear = fit[1] + v * fit[4];
                for (int x = 0; x < width; x++)
                {
                    int i = x + y * width;
                    double u = x * xScale - 1;
                    double brightness = constant + u * (linear + u * fit[3]);
                    corrected[i] = (byte)Math.Min(255, light[i] * 255 / Math.Max(1, brightness));
                }
            }
            paper = corrected;
        }
        return paper;
    }

    private static double[]? FitPaper(byte[] light, byte[] paper, int width, int height, double xScale, double yScale)
    {
        const int terms = 6;
        int threshold = Otsu(paper);
        var equations = new double[terms, terms + 1];
        Span<double> basis = stackalloc double[terms];
        basis[0] = 1;
        int xStep = width >= 12 ? 4 : 1, yStep = height >= 12 ? 4 : 1;
        for (int y = 0; y < height; y += yStep)
        {
            double v = y * yScale - 1;
            basis[2] = v;
            basis[5] = v * v;
            for (int x = 0; x < width; x += xStep)
            {
                int i = x + y * width;
                if (paper[i] < threshold) continue;
                double u = x * xScale - 1;
                basis[1] = u;
                basis[3] = u * u;
                basis[4] = u * v;
                for (int row = 0; row < terms; row++)
                {
                    for (int col = 0; col <= row; col++)
                        equations[row, col] += basis[row] * basis[col];
                    equations[row, terms] += basis[row] * light[i];
                }
            }
        }

        double samples = equations[0, 0];
        if (samples == 0) return null;
        double mean = equations[0, terms] / samples;
        for (int row = 0; row < terms; row++)
            for (int col = row + 1; col < terms; col++)
                equations[row, col] = equations[col, row];

        // Solve by elimination with partial pivoting. Narrow or sparse samples may only support a constant.
        for (int col = 0; col < terms; col++)
        {
            int pivot = col;
            for (int row = col + 1; row < terms; row++)
                if (Math.Abs(equations[row, col]) > Math.Abs(equations[pivot, col])) pivot = row;
            double divisor = equations[pivot, col];
            if (Math.Abs(divisor) < samples * 1e-10) return [mean, 0, 0, 0, 0, 0];
            for (int j = col; j <= terms; j++)
                (equations[col, j], equations[pivot, j]) = (equations[pivot, j], equations[col, j]);
            for (int j = col; j <= terms; j++)
                equations[col, j] /= divisor;
            for (int row = 0; row < terms; row++)
            {
                if (row == col) continue;
                double factor = equations[row, col];
                for (int j = col; j <= terms; j++)
                    equations[row, j] -= factor * equations[col, j];
            }
        }
        var fit = new double[terms];
        for (int i = 0; i < terms; i++) fit[i] = equations[i, terms];
        return fit;
    }

    private static bool[] FillOutline(bool[] lines, int width, int height, int radius)
    {
        var enclosed = Expand(lines, width, height, radius, value: true);
        FillInlandWater(enclosed, width, height);
        return Expand(enclosed, width, height, radius, value: false);
    }

    private static void FillInlandWater(bool[] land, int width, int height)
    {
        var queue = new int[land.Length];
        int count = 0;
        for (int x = 0; x < width; x++)
        {
            Enqueue(x);
            Enqueue(x + (height - 1) * width);
        }
        for (int y = 1; y < height - 1; y++)
        {
            Enqueue(y * width);
            Enqueue(y * width + width - 1);
        }
        count = Flood(land, width, queue, count, from: false, to: true);
        // The flood's queue contains all water that reaches the picture edge.
        Array.Fill(land, true);
        foreach (int i in queue.AsSpan(0, count)) land[i] = false;

        void Enqueue(int i)
        {
            if (land[i]) return;
            land[i] = true;
            queue[count++] = i;
        }
    }

    // A separable square dilation (or erosion when expanding water).
    private static bool[] Expand(bool[] source, int width, int height, int radius, bool value)
    {
        if (radius == 0) return source;
        var temp = new bool[source.Length];
        var result = new bool[source.Length];
        var latest = new int[width];
        for (int y = 0; y < height; y++)
        {
            int start = y * width, last = -radius - 1;
            for (int x = -radius; x < width; x++)
            {
                int look = x + radius;
                if (look < width && source[start + look] == value) last = look;
                if (x >= 0) temp[start + x] = (last >= x - radius) == value;
            }
        }
        Array.Fill(latest, -radius - 1);
        for (int y = -radius; y < height; y++)
        {
            int look = y + radius;
            for (int x = 0; x < width; x++)
            {
                if (look < height && temp[look * width + x] == value) latest[x] = look;
                if (y >= 0) result[y * width + x] = (latest[x] >= y - radius) == value;
            }
        }
        return result;
    }

    private static void ApplyFlips(sbyte[] cells, int width, LandGuide placement, IReadOnlyList<(double X, double Y)> flips)
    {
        var queue = new int[cells.Length];
        foreach (var (x, y) in flips)
        {
            if (!(x >= 0 && x < 1 && y >= 0 && y < 1)) continue;
            // Flip the cell under the clicked point, which may lie anywhere inside a large picture pixel.
            double cellX = (placement.X0 + x * placement.Width) / LandField.Cell;
            double cellZ = (placement.Z0 + (1 - y) * placement.Height) / LandField.Cell;
            if (!(cellX >= 0 && cellX < width && cellZ >= 0 && cellZ < width)) continue;
            int i = (int)cellX + (int)cellZ * width;
            sbyte from = cells[i];
            if (from == 0) continue;
            sbyte to = (sbyte)-from;
            cells[i] = to;
            queue[0] = i;
            Flood(cells, width, queue, 1, from, to);
        }
    }

    private static int Flood<T>(T[] cells, int width, int[] queue, int count, T from, T to) where T : IEquatable<T>
    {
        for (int head = 0; head < count; head++)
        {
            int i = queue[head], x = i % width;
            if (x > 0) Visit(i - 1);
            if (x < width - 1) Visit(i + 1);
            if (i >= width) Visit(i - width);
            if (i < cells.Length - width) Visit(i + width);
        }
        return count;

        void Visit(int i)
        {
            if (!cells[i].Equals(from)) return;
            cells[i] = to;
            queue[count++] = i;
        }
    }

    /// <summary>Samples the picture at world-cell centres, tidies the covered cells, then applies flips.</summary>
    public static LandMask ToMask(bool[] picturePixelLand, int pixelWidth, int pixelHeight, LandGuide placement,
        int worldSize, int order, int cleanUp, int smooth, IReadOnlyList<(double X, double Y)>? flips = null)
    {
        int width = worldSize / LandField.Cell;
        var cells = new sbyte[width * width];
        double pictureWidth = placement.Width, pictureHeight = placement.Height;
        if (pixelWidth <= 0 || pixelHeight <= 0 || !double.IsFinite(pictureWidth) || pictureWidth <= 0
            || !double.IsFinite(pictureHeight) || pictureHeight <= 0)
            return LandMask.FromCells(cells, width) with { Order = order };

        for (int z = 0; z < width; z++)
        {
            double v = ((z + 0.5) * LandField.Cell - placement.Z0) / pictureHeight;
            if (!(v >= 0 && v < 1)) continue;
            int row = Math.Min(pixelHeight - 1, (int)((1 - v) * pixelHeight)) * pixelWidth;
            for (int x = 0; x < width; x++)
            {
                double u = ((x + 0.5) * LandField.Cell - placement.X0) / pictureWidth;
                if (!(u >= 0 && u < 1)) continue;
                cells[x + z * width] = picturePixelLand[row + (int)(u * pixelWidth)] ? (sbyte)1 : (sbyte)-1;
            }
        }
        if (smooth > 0) Smooth(cells, width, (Math.Clamp(smooth, 1, 100) + 19) / 20);
        int minimum = Math.Clamp(cleanUp, 0, 100) * (4 * LandShapes.MinPatchCells) / 100;
        if (minimum > 1)
        {
            FindPatches(cells, width, minimum, 1, cleanUp: true);
            FindPatches(cells, width, minimum, -1, cleanUp: true);
        }
        if (flips is { Count: > 0 }) ApplyFlips(cells, width, placement, flips);
        return LandMask.FromCells(cells, width) with { Order = order };
    }

    private static void Smooth(sbyte[] cells, int width, int radius)
    {
        int stride = width + 1;
        var sums = new int[stride * stride];
        for (int z = 0; z < width; z++)
        {
            int sum = 0;
            for (int x = 0; x < width; x++)
            {
                sum += cells[x + z * width];
                sums[x + 1 + (z + 1) * stride] = sum + sums[x + 1 + z * stride];
            }
        }
        for (int z = 0; z < width; z++)
        {
            int top = Math.Max(0, z - radius) * stride, bottom = Math.Min(width, z + radius + 1) * stride;
            for (int x = 0; x < width; x++)
            {
                int i = x + z * width;
                if (cells[i] == 0) continue;
                int left = Math.Max(0, x - radius), right = Math.Min(width, x + radius + 1);
                int sum = sums[bottom + right] - sums[bottom + left] - sums[top + right] + sums[top + left];
                if (sum != 0) cells[i] = (sbyte)Math.Sign(sum);
            }
        }
    }

    /// <summary>Counts traced islands below the terrain cleanup's minimum patch size.</summary>
    public static int SmallIslands(LandMask mask, int worldSize) =>
        mask.Width == worldSize / LandField.Cell && mask.Decode() is { } cells
            ? FindPatches(cells, mask.Width, LandShapes.MinPatchCells, 1, cleanUp: false) : 0;

    private static int FindPatches(sbyte[] cells, int width, int minimum, sbyte value, bool cleanUp)
    {
        var visited = new bool[cells.Length];
        var queue = new int[cells.Length];
        int small = 0, count = 0;
        for (int start = 0; start < cells.Length; start++)
        {
            if (visited[start] || cells[start] != value) continue;
            queue[0] = start;
            visited[start] = true;
            count = 1;
            bool touchesOpposite = false;
            for (int head = 0; head < count; head++)
            {
                int i = queue[head], x = i % width;
                if (x > 0) touchesOpposite |= Visit(i - 1);
                if (x < width - 1) touchesOpposite |= Visit(i + 1);
                if (i >= width) touchesOpposite |= Visit(i - width);
                if (i < cells.Length - width) touchesOpposite |= Visit(i + width);
            }
            if (count >= minimum) continue;
            small++;
            if (cleanUp && touchesOpposite)
                foreach (int i in queue.AsSpan(0, count)) cells[i] = (sbyte)-value;
        }
        return small;

        bool Visit(int i)
        {
            if (cells[i] != value) return cells[i] == -value;
            if (!visited[i])
            {
                visited[i] = true;
                queue[count++] = i;
            }
            return false;
        }
    }
}
