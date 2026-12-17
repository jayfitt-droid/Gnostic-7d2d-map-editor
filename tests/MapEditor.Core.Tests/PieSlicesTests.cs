using MapEditor.Core.Rendering;

namespace MapEditor.Core.Tests;

public sealed class PieSlicesTests
{
    [Fact]
    public void A_single_share_fills_the_circle()
    {
        Assert.Equal(new PieSlice(0, 360), Assert.Single(PieSlices.FromShares([100])));
    }

    public static TheoryData<double[], double[], double[]> SliceAngles => new()
    {
        // Two shares follow input order clockwise.
        { [75, 25], [0, 270], [270, 90] },
        // Nonpositive shares keep their positions without taking space.
        { [25, 0, -10, 75, 0], [0, 90, 90, 90, 360], [90, 0, 0, 270, 0] },
        // Non-finite shares take no space.
        { [50, double.NaN, double.PositiveInfinity], [0, 360, 360], [360, 0, 0] },
    };

    [Theory]
    [MemberData(nameof(SliceAngles))]
    public void Shares_give_slices_in_input_order_with_only_positive_finite_shares_taking_space(
        double[] shares, double[] startAngles, double[] sweepAngles)
    {
        var expected = startAngles.Zip(sweepAngles, (start, sweep) => new PieSlice(start, sweep));

        Assert.Equal<PieSlice>(expected, PieSlices.FromShares(shares));
    }

    [Theory]
    [InlineData(99.9)]
    [InlineData(100.1)]
    public void Rounded_shares_fill_the_circle(double total)
    {
        var slices = PieSlices.FromShares([60, total - 60]);

        Assert.Equal(360 * (60 / total), slices[0].SweepAngle, precision: 10);
        Assert.Equal(slices[0].SweepAngle, slices[1].StartAngle);
        Assert.Equal(360, slices[1].StartAngle + slices[1].SweepAngle);
    }

    [Fact]
    public void No_positive_shares_give_no_slices()
    {
        Assert.Empty(PieSlices.FromShares([0, -10, 0]));
        Assert.Empty(PieSlices.FromShares([]));
    }

    [Fact]
    public void Donut_has_gaps_between_segments()
    {
        Assert.Equal<PieSlice>([new(1, 268), new(271, 88)], PieSlices.DonutFromShares([75, 25]));
    }

    [Fact]
    public void Donut_keeps_a_tiny_share_visible_and_a_single_share_whole()
    {
        var slices = PieSlices.DonutFromShares([99.9, 0.1]);
        Assert.True(slices[1].SweepAngle > 0);
        Assert.Equal(0.18, slices[1].SweepAngle, precision: 9);

        var single = PieSlices.DonutFromShares([0, 100]);
        Assert.Equal(new PieSlice(0, 0), single[0]);
        Assert.Equal(new PieSlice(0, 360), single[1]);
    }
}
