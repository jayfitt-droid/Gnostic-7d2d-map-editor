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

    private static double Usable(double share) => double.IsFinite(share) && share > 0 ? share : 0;
}
