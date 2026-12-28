using System.Numerics;
using MapEditor.Core.Model;

namespace MapEditor.Core.GameLink;

/// <summary>Control points in north-up map metres from the north-west corner.</summary>
public sealed class CameraPathSettings
{
    public string Name { get; set; } = "";
    public List<CameraPathPoint> Points { get; set; } = [];
    public int Height { get; set; } = 40;
    public int Speed { get; set; } = 15;

    public CameraPathSettings Clone() => new() { Name = Name, Points = [.. Points], Height = Height, Speed = Speed };

    internal void Normalize(int size)
    {
        Points ??= [];
        Points.RemoveAll(p => !double.IsFinite(p.X) || !double.IsFinite(p.Y) ||
            p.X < 0 || p.Y < 0 || p.X >= size || p.Y >= size);
        Height = Math.Clamp(Height, 5, 300);
        Speed = Math.Clamp(Speed, 2, 60);
    }
}

public readonly record struct CameraPathPoint(double X, double Y);

public sealed record GameLinkFlightPath(IReadOnlyList<Vector3> Points, double Length, double Duration, bool TooLong)
{
    private const float Spacing = 4f;
    private const double SmoothingRadius = 50;

    public static GameLinkFlightPath Build(World world, CameraPathSettings settings)
    {
        int half = world.Size / 2;
        var lower = new Vector2(-half);
        var upper = new Vector2(world.Size - half - 1);
        var controls = new List<Vector2>();
        foreach (var p in settings.Points)
        {
            var point = Vector2.Clamp(new((float)(p.X - half), (float)(half - p.Y)), lower, upper);
            if (controls.Count == 0 || Vector2.DistanceSquared(controls[^1], point) >= 0.0001f)
                controls.Add(point);
        }

        if (controls.Count < 2) return new([], 0, 0, false);
        var samples = new List<Vector2> { controls[0] };
        Vector2 previous = controls[0];
        float remaining = Spacing;
        for (int i = 0; i < controls.Count - 1; i++)
        {
            var a = controls[i];
            var b = controls[i + 1];
            var before = i > 0 ? controls[i - 1] : 2 * a - b;
            var after = i + 2 < controls.Count ? controls[i + 2] : 2 * b - a;
            int steps = (int)Math.Ceiling(Vector2.Distance(a, b) * 2);
            for (int j = 1; j <= steps; j++)
            {
                var next = j == steps ? b : Vector2.Clamp(Curve(before, a, b, after, (float)j / steps), lower, upper);
                float distance = Vector2.Distance(previous, next);
                while (distance >= remaining)
                {
                    previous = Vector2.Lerp(previous, next, remaining / distance);
                    if (samples.Count == GameLinkFlightRequest.MaximumPoints) return new([], 0, 0, true);
                    if (samples[^1] != previous) samples.Add(previous);
                    distance = Vector2.Distance(previous, next);
                    remaining = Spacing;
                }
                remaining -= distance;
                previous = next;
            }
            // Keep each knot in the flown polyline, including short legs and tight reversals.
            if (samples[^1] != b)
            {
                if (samples.Count == GameLinkFlightRequest.MaximumPoints) return new([], 0, 0, true);
                samples.Add(b);
                remaining = Spacing;
            }
        }

        var ground = new float[samples.Count];
        var distances = new double[samples.Count];
        var elevationIntegral = new double[samples.Count];
        int height = Math.Clamp(settings.Height, 5, 300);
        for (int i = 0; i < samples.Count; i++)
        {
            var p = samples[i];
            ground[i] = GroundHeight(world.Height, p + new Vector2(half));
            if (i == 0) continue;
            float leg = Vector2.Distance(samples[i - 1], p);
            distances[i] = distances[i - 1] + leg;
            elevationIntegral[i] = elevationIntegral[i - 1] + leg * (ground[i - 1] + ground[i]) / 2;
        }

        var points = new Vector3[samples.Count];
        double length = 0;
        for (int i = 0; i < points.Length; i++)
        {
            double start = Math.Max(0, distances[i] - SmoothingRadius);
            double end = Math.Min(distances[^1], distances[i] + SmoothingRadius);
            float average = height + (float)((IntegralAt(end) - IntegralAt(start)) / (end - start));
            float y = Math.Min(GameLinkFlightRequest.MaximumHeight, Math.Max(ground[i] + 5, average));
            points[i] = new(samples[i].X, y, samples[i].Y);
            if (i > 0) length += Vector3.Distance(points[i - 1], points[i]);
        }

        return new(points, length, length / Math.Clamp(settings.Speed, 2, 60), false);

        double IntegralAt(double distance)
        {
            int next = Array.BinarySearch(distances, distance);
            if (next >= 0) return elevationIntegral[next];
            next = ~next;
            int previous = next - 1;
            double leg = distance - distances[previous];
            double fraction = leg / (distances[next] - distances[previous]);
            double y = ground[previous] + fraction * (ground[next] - ground[previous]);
            return elevationIntegral[previous] + leg * (ground[previous] + y) / 2;
        }
    }

    /// <summary>
    /// The path's line in north-up map metres, for the map. A path that is too long to fly has straight lines between its
    /// points. A path with one distinct point gives that point.
    /// </summary>
    public static IReadOnlyList<Vector2> MapLine(World world, CameraPathSettings settings)
    {
        var flight = Build(world, settings);
        if (flight.Points.Count > 0) return flight.MapPoints(world);
        return [.. settings.Points.Take(flight.TooLong ? int.MaxValue : 1).Select(p => new Vector2((float)p.X, (float)p.Y))];
    }

    /// <summary>The corners of the area that <see cref="MapLine"/> covers, or null for a path with no points.</summary>
    public static (Vector2 Min, Vector2 Max)? MapBounds(World world, CameraPathSettings settings)
    {
        var line = MapLine(world, settings);
        return line.Count == 0 ? null : (line.Aggregate(Vector2.Min), line.Aggregate(Vector2.Max));
    }

    /// <summary>The flown points in north-up map metres.</summary>
    public IReadOnlyList<Vector2> MapPoints(World world)
    {
        int half = world.Size / 2;
        return [.. Points.Select(p => new Vector2(half + p.X, world.Size - (half + p.Z)))];
    }

    private static float GroundHeight(Grid<ushort> height, Vector2 at)
    {
        int x = (int)at.X, z = (int)at.Y;
        int east = Math.Min(x + 1, height.Width - 1), north = Math.Min(z + 1, height.Height - 1);
        float southHeight = float.Lerp(height[x, z], height[east, z], at.X - x);
        float northHeight = float.Lerp(height[x, north], height[east, north], at.X - x);
        return float.Lerp(southHeight, northHeight, at.Y - z) / 257f;
    }

    private static Vector2 Curve(Vector2 before, Vector2 a, Vector2 b, Vector2 after, float fraction)
    {
        float t1 = MathF.Sqrt(Vector2.Distance(before, a));
        float t2 = t1 + MathF.Sqrt(Vector2.Distance(a, b));
        float t3 = t2 + MathF.Sqrt(Vector2.Distance(b, after));
        float t = t1 + (t2 - t1) * fraction;
        Vector2 Blend(Vector2 left, Vector2 right, float start, float end) =>
            Vector2.Lerp(left, right, (t - start) / (end - start));

        var first = Blend(before, a, 0, t1);
        var middle = Blend(a, b, t1, t2);
        var last = Blend(b, after, t2, t3);
        return Blend(Blend(first, middle, 0, t2), Blend(middle, last, t1, t3), t1, t2);
    }
}
