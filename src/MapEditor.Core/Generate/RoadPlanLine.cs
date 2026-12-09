using System.Collections.Immutable;

namespace MapEditor.Core.Generate;

public static class RoadPlanLine
{
    /// <summary>Keeps a subset of the road samples within the given drawing tolerance in metres.</summary>
    public static ImmutableArray<RoadPlanPoint> Simplify(ImmutableArray<RoadPlanPoint> line, double tolerance)
    {
        if (line.IsDefaultOrEmpty || line.Length <= 2 || !(tolerance > 0)) return line;

        // Ramer-Douglas-Peucker, with a stack so long routes do not recurse.
        var keep = new bool[line.Length];
        keep[0] = keep[^1] = true;
        var pending = new Stack<(int Start, int End)>();
        pending.Push((0, line.Length - 1));
        double toleranceSquared = tolerance * tolerance;
        while (pending.TryPop(out var segment))
        {
            var a = line[segment.Start];
            var b = line[segment.End];
            double dx = (double)b.X - a.X, dz = (double)b.Z - a.Z;
            double lengthSquared = dx * dx + dz * dz;
            int farthest = 0;
            double limit = toleranceSquared;
            for (int i = segment.Start + 1; i < segment.End; i++)
            {
                double px = (double)line[i].X - a.X, pz = (double)line[i].Z - a.Z;
                double t = lengthSquared == 0 ? 0 : Math.Clamp((px * dx + pz * dz) / lengthSquared, 0, 1);
                double ex = px - t * dx, ez = pz - t * dz;
                double distanceSquared = ex * ex + ez * ez;
                if (distanceSquared <= limit) continue;
                limit = distanceSquared;
                farthest = i;
            }
            if (farthest == 0) continue;
            keep[farthest] = true;
            pending.Push((segment.Start, farthest));
            pending.Push((farthest, segment.End));
        }

        var simplified = ImmutableArray.CreateBuilder<RoadPlanPoint>();
        for (int i = 0; i < keep.Length; i++)
            if (keep[i]) simplified.Add(line[i]);
        return simplified.ToImmutable();
    }
}
