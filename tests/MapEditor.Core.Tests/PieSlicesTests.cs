using MapEditor.Core.Rendering;

namespace MapEditor.Core.Tests;

public sealed class PieSlicesTests
{
    [Fact]
    public void A_single_share_fills_the_circle()
    {
        Assert.Equal(new PieSlice(0, 360), Assert.Single(PieSlices.FromShares([100])));
    }

    [Fact]
    public void Two_shares_follow_input_order_clockwise()
    {
        Assert.Equal<PieSlice>([new(0, 270), new(270, 90)], PieSlices.FromShares([75, 25]));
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
    public void Nonpositive_shares_keep_their_position_without_taking_space()
    {
        Assert.Equal<PieSlice>([new(0, 90), new(90, 0), new(90, 0), new(90, 270), new(360, 0)],
            PieSlices.FromShares([25, 0, -10, 75, 0]));
    }

    [Fact]
    public void Non_finite_shares_take_no_space()
    {
        Assert.Equal<PieSlice>([new(0, 360), new(360, 0), new(360, 0)],
            PieSlices.FromShares([50, double.NaN, double.PositiveInfinity]));
    }

    [Fact]
    public void No_positive_shares_give_no_slices()
    {
        Assert.Empty(PieSlices.FromShares([0, -10, 0]));
        Assert.Empty(PieSlices.FromShares([]));
    }
}
