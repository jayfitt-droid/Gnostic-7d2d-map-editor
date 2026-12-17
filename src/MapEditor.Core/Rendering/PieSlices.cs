namespace MapEditor.Core.Rendering;

public readonly record struct PieSlice(double StartAngle, double SweepAngle);

public static class PieSlices
{
    /// <summary>Returns one slice per share, in degrees clockwise from the top. Nonpositive and non-finite shares have zero sweep.</summary>
    public static IReadOnlyList<PieSlice> FromShares(IReadOnlyList<double> shares)
    {
        double total = 0;
        foreach (double share in shares)
            total += Usable(share);
        if (total == 0) return [];

        var slices = new PieSlice[shares.Count];
        double cumulative = 0;
        double start = 0;
        for (int i = 0; i < shares.Count; i++)
        {
            cumulative += Usable(shares[i]);
            double end = (cumulative / total) * 360;
            slices[i] = new PieSlice(start, end - start);
            start = end;
        }
        return slices;
    }

    /// <summary>Leaves a gap of up to two degrees, with at least half of each slice kept visible.</summary>
    public static IReadOnlyList<PieSlice> DonutFromShares(IReadOnlyList<double> shares)
    {
        var slices = FromShares(shares);
        return slices.Select(slice =>
        {
            if (slice.SweepAngle == 360) return slice;

            double gap = Math.Min(2, slice.SweepAngle / 2);
            return new PieSlice(slice.StartAngle + gap / 2, slice.SweepAngle - gap);
        }).ToArray();
    }

    private static double Usable(double share) => double.IsFinite(share) && share > 0 ? share : 0;
}
