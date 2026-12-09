using System.Collections.Immutable;
using MapEditor.Core.Generate;

namespace MapEditor.Core.Tests;

public class RoadPlanLineTests
{
    [Fact]
    public void DropsCollinearPointsAndKeepsEndpoints()
    {
        ImmutableArray<RoadPlanPoint> line = [new(0, 0), new(2, 1), new(4, 2), new(6, 3)];

        Assert.Equal<RoadPlanPoint>([line[0], line[^1]], RoadPlanLine.Simplify(line, 0.5));
    }

    [Fact]
    public void KeepsCornersBeyondTheTolerance()
    {
        ImmutableArray<RoadPlanPoint> line = [new(0, 0), new(2, 2), new(4, 0), new(6, 0)];

        Assert.Equal<RoadPlanPoint>(line, RoadPlanLine.Simplify(line, 0.5));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void ReturnsShortLinesUnchanged(int length)
    {
        ImmutableArray<RoadPlanPoint> line = [.. Enumerable.Range(0, length).Select(x => new RoadPlanPoint(x, x))];

        Assert.Equal(line, RoadPlanLine.Simplify(line, 1));
    }

    [Fact]
    public void RetainsOriginalVerticesAndKeepsEverySampleWithinTolerance()
    {
        const double tolerance = 0.7;
        ImmutableArray<RoadPlanPoint> line = [.. Enumerable.Range(0, 200)
            .Select(i => new RoadPlanPoint(i, 10 * MathF.Sin(i / 8f) + 0.3f * MathF.Cos(i)))];

        var simplified = RoadPlanLine.Simplify(line, tolerance);

        Assert.True(simplified.Length < line.Length);
        int start = 0;
        foreach (var endPoint in simplified.Skip(1))
        {
            int end = line.IndexOf(endPoint, start + 1);
            Assert.True(end > start);
            for (int i = start + 1; i < end; i++)
                Assert.InRange(DistanceToSegment(line[i], line[start], endPoint), 0, tolerance);
            start = end;
        }
        Assert.Equal(line.Length - 1, start);
    }

    [Fact]
    public void KeepsAnOvershootPastAnEndpoint()
    {
        ImmutableArray<RoadPlanPoint> line = [new(0, 0), new(4, 0), new(2, 0)];

        Assert.Equal<RoadPlanPoint>(line, RoadPlanLine.Simplify(line, 0.5));
    }

    [Fact]
    public void KeepsAVisibleLoopWithCoincidentEndpoints()
    {
        ImmutableArray<RoadPlanPoint> line = [new(0, 0), new(4, 0), new(0, 0)];

        Assert.Equal<RoadPlanPoint>(line, RoadPlanLine.Simplify(line, 0.5));
    }

    private static double DistanceToSegment(RoadPlanPoint point, RoadPlanPoint a, RoadPlanPoint b)
    {
        double dx = b.X - a.X, dz = b.Z - a.Z;
        double t = Math.Clamp(((point.X - a.X) * dx + (point.Z - a.Z) * dz) / (dx * dx + dz * dz), 0, 1);
        return Math.Sqrt(Math.Pow(point.X - (a.X + t * dx), 2) + Math.Pow(point.Z - (a.Z + t * dz), 2));
    }
}
