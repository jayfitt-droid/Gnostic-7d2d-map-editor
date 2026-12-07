using System.Text.Json.Serialization;
using MapEditor.Core.Edit;

namespace MapEditor.Core.Ops;

/// <summary>A box in world metres (Z from the south), with its own coastline settings.</summary>
public sealed record LandBox(int X0, int Z0, int X1, int Z1, bool CutsWater = false, int Seed = 1,
    int Fill = 60, int Roughness = 50, int Order = 0)
{
    public const int MinFill = 10, MaxFill = 80;

    [JsonIgnore] public GridRect Bounds => new(X0, Z0, X1, Z1);
}

/// <summary>The editable sources of a drawn coastline.</summary>
public sealed class LandDrawing
{
    private readonly List<LandBox> _boxes = [];
    public List<LandBox> Boxes { get => _boxes; init => _boxes = value ?? []; }

    private readonly List<LandStroke> _strokes = [];
    public List<LandStroke> Strokes { get => _strokes; init => _strokes = value ?? []; }

    private readonly List<LandMask> _masks = [];
    public List<LandMask> Masks { get => _masks; init => _masks = value ?? []; }

    [JsonIgnore] public bool IsEmpty => Boxes.Count == 0 && Strokes.Count == 0 && Masks.Count == 0;

    public LandDrawing Clone() => new() { Boxes = [.. Boxes], Strokes = [.. Strokes], Masks = [.. Masks] };

    public bool SameLand(LandDrawing? other) =>
        other is null ? IsEmpty
            : Boxes.ToHashSet().SetEquals(other.Boxes) && Strokes.Count == other.Strokes.Count
                && Masks.SequenceEqual(other.Masks)
                && Strokes.Zip(other.Strokes).All(pair => pair.First.Order == pair.Second.Order
                    && pair.First.CutsWater == pair.Second.CutsWater
                    && pair.First.Radius == pair.Second.Radius
                    && pair.First.Points.SequenceEqual(pair.Second.Points));

    /// <summary>Applies boxes, strokes and masks in drawing order.</summary>
    internal void Rasterize(int worldSize, bool[] land, sbyte[] forced)
    {
        int w = worldSize / LandField.Cell;
        var masks = Masks.Count == 0 ? [] : Masks.Where(mask => mask is not null && mask.Width == w && mask.HasValidRuns()).ToArray();
        if (Strokes.Count == 0 && masks.Length == 0)
        {
            foreach (var box in Boxes.OrderBy(b => b.CutsWater))
                RasterizeBox(box, worldSize, w, land, forced);
            return;
        }

        var items = Boxes.Select(box => (box.Order, Box: (LandBox?)box, Stroke: (LandStroke?)null, Mask: (LandMask?)null))
            .Concat(Strokes.Select(stroke => (stroke.Order, Box: (LandBox?)null, Stroke: (LandStroke?)stroke, Mask: (LandMask?)null)))
            .Concat(masks.Select(mask => (mask.Order, Box: (LandBox?)null, Stroke: (LandStroke?)null, Mask: (LandMask?)mask)));
        var waterShapes = new bool[land.Length];
        foreach (var group in items.GroupBy(item => item.Order).OrderBy(group => group.Key))
        {
            // A water box blocks land boxes with the same order even if it appears later in the list.
            foreach (var item in group)
                if (item.Box is { CutsWater: true } water)
                    RasterizeBox(water, worldSize, w, land, forced, waterShapes, markWaterShape: true);

            foreach (var item in group)
            {
                if (item.Box is { } box)
                    RasterizeBox(box, worldSize, w, land, forced, box.CutsWater ? null : waterShapes);
                else if (item.Stroke is { } stroke)
                    stroke.Rasterize(worldSize, w, land, forced);
                else if (item.Mask?.Decode() is { } cells)
                    for (int i = 0; i < cells.Length; i++)
                    {
                        if (cells[i] == 0) continue;
                        land[i] = cells[i] > 0;
                        forced[i] = cells[i] < 0 ? (sbyte)-1 : (sbyte)0;
                    }
            }
        }
    }

    private static void RasterizeBox(LandBox box, int worldSize, int w, bool[] land, sbyte[] forced,
        bool[]? waterShapes = null, bool markWaterShape = false)
    {
        var bounds = box.Bounds.Clamp(worldSize, worldSize);
        if (bounds.IsEmpty) return;
        int width = bounds.X1 - bounds.X0, depth = bounds.Z1 - bounds.Z0;
        var noise = new Noise(box.Seed);
        float rough = Math.Clamp(box.Roughness, 0, 100) / 100f;
        float fill = Math.Clamp(box.Fill, LandBox.MinFill, LandBox.MaxFill) / 100f;
        int x0 = bounds.X0 / LandField.Cell, x1 = Math.Min(w, (bounds.X1 + LandField.Cell - 1) / LandField.Cell);
        int z0 = bounds.Z0 / LandField.Cell, z1 = Math.Min(w, (bounds.Z1 + LandField.Cell - 1) / LandField.Cell);
        Parallel.For(z0, z1, z =>
        {
            float v = ((z + 0.5f) * LandField.Cell - bounds.Z0) / depth;
            if (v < 0 || v >= 1) return;
            float b = Axis(v, bounds.Z0 == 0, bounds.Z1 == worldSize);
            for (int x = x0; x < x1; x++)
            {
                int i = x + z * w;
                float u = ((x + 0.5f) * LandField.Cell - bounds.X0) / width;
                if (u < 0 || u >= 1) continue;
                if (!box.CutsWater)
                {
                    if (waterShapes?[i] == true) continue;
                    forced[i] = 0; // Cleanup may only add land within a land box.
                }
                if (!markWaterShape && land[i] == !box.CutsWater) continue;
                float a = Axis(u, bounds.X0 == 0, bounds.X1 == worldSize);
                if (!InsideBoxShape(noise, rough, fill, u, v, a, b)) continue;
                if (markWaterShape)
                {
                    waterShapes![i] = true;
                    continue;
                }
                land[i] = !box.CutsWater;
                if (box.CutsWater) forced[i] = -1;
            }
        });
    }

    private static bool InsideBoxShape(Noise noise, float rough, float fill, float u, float v, float a, float b)
    {
        // The rounded base and the fade both keep the coast off the box's sides. Noise is
        // measured in fractions of the box, so it moves with the box and scales with its size.
        float outline = a * a * (0.75f + 0.25f * a) + b * b * (0.75f + 0.25f * b);
        float variation = noise.Fbm(u * 3 + 12.3f, v * 3 + 5.7f, 4) * (0.12f + 0.58f * rough);
        float fade = Math.Clamp((1 - Math.Max(a, b)) / 0.17f, 0, 1);
        return fade * (0.14f + fill + variation) > outline;
    }

    // At a world edge, the rounded shape continues through the edge, as if the rest of it were off the map.
    private static float Axis(float t, bool lowEdge, bool highEdge) =>
        lowEdge ? (highEdge ? 0 : t) : highEdge ? 1 - t : MathF.Abs(2 * t - 1);
}
