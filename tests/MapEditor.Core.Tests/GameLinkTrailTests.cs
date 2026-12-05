using MapEditor.Core.GameLink;

namespace MapEditor.Core.Tests;

public sealed class GameLinkTrailTests
{
    [Theory]
    [InlineData("other world", "save")]
    [InlineData("world", "other save")]
    public void A_different_world_or_save_starts_a_fresh_trail(string world, string save)
    {
        var trail = new GameLinkTrail();
        trail.Add("world", "save", 0, 0);
        trail.Add("world", "save", 3, 0);

        Assert.True(trail.Add(world, save, 3, 0));

        var segment = Assert.Single(trail.Segments);
        Assert.Equal(new GameLinkTrailPoint(3, 0), Assert.Single(segment.Points));
        Assert.Equal(1, trail.PointCount);
    }

    [Fact]
    public void Ignores_points_less_than_two_metres_from_the_last_recorded_point()
    {
        var trail = new GameLinkTrail();
        Assert.True(trail.Add("world", "save", 0, 0));
        Assert.False(trail.Add("world", "save", 0, 0));
        Assert.False(trail.Add("world", "save", 1, 1));
        Assert.True(trail.Add("world", "save", 2, 0));

        Assert.Equal(2, Assert.Single(trail.Segments).Points.Count);
    }

    [Fact]
    public void A_jump_over_150_metres_starts_a_new_segment()
    {
        var trail = new GameLinkTrail();
        trail.Add("world", "save", 0, 0);
        trail.Add("world", "save", 90, 120);
        trail.Add("world", "save", 180, 241);

        Assert.Collection(trail.Segments,
            segment => Assert.Equal(2, segment.Points.Count),
            segment => Assert.Equal(new GameLinkTrailPoint(180, 241), Assert.Single(segment.Points)));
    }

    [Fact]
    public void A_break_starts_a_segment_even_if_the_next_point_is_nearby()
    {
        var trail = new GameLinkTrail();
        trail.Add("world", "save", 0, 0);
        trail.Break();

        Assert.Single(trail.Segments);
        Assert.True(trail.Add("world", "save", 1, 0));
        Assert.Collection(trail.Segments,
            segment => Assert.Equal(new GameLinkTrailPoint(0, 0), Assert.Single(segment.Points)),
            segment => Assert.Equal(new GameLinkTrailPoint(1, 0), Assert.Single(segment.Points)));
    }

    [Fact]
    public void Clear_removes_all_points_and_allows_a_fresh_start()
    {
        var trail = new GameLinkTrail();
        trail.Add("world", "save", 0, 0);
        trail.Break();
        trail.Add("world", "save", 10, 0);

        trail.Clear();

        Assert.Empty(trail.Segments);
        Assert.Equal(0, trail.PointCount);
        Assert.True(trail.Add("world", "save", 10, 0));
        Assert.Single(Assert.Single(trail.Segments).Points);
    }

    [Fact]
    public void The_cap_discards_old_segments_and_trims_the_oldest_remaining_segment()
    {
        var trail = new GameLinkTrail();
        trail.Add("world", "save", 0, 0);
        trail.Break();
        for (int i = 1; i < GameLinkTrail.PointLimit; i++)
            trail.Add("world", "save", 2 * i, 0);
        Assert.Equal(GameLinkTrail.PointLimit, trail.PointCount);

        trail.Add("world", "save", 2 * GameLinkTrail.PointLimit, 0);

        var segment = Assert.Single(trail.Segments);
        Assert.InRange(trail.PointCount, 1, GameLinkTrail.PointLimit);
        Assert.Equal(trail.PointCount, segment.Points.Count);
        Assert.Equal(new GameLinkTrailPoint(2 * (GameLinkTrail.PointLimit + 1 - trail.PointCount), 0), segment.Points[0]);
        Assert.Equal(new GameLinkTrailPoint(2 * GameLinkTrail.PointLimit, 0), segment.Points[^1]);
        Assert.Equal(segment.Points[0], segment.Min);
        Assert.Equal(segment.Points[^1], segment.Max);
    }

    [Fact]
    public void The_cap_can_drop_whole_old_segments_without_trimming_the_next_one()
    {
        var trail = new GameLinkTrail();
        for (int i = 0; i < 1_024; i++)
            trail.Add("world", "save", 2 * i, 0);
        trail.Break();
        int x = 0;
        while (trail.PointCount < GameLinkTrail.PointLimit)
            trail.Add("world", "save", x++ * 2, 10);

        trail.Add("world", "save", x * 2, 10);

        var segment = Assert.Single(trail.Segments);
        Assert.Equal(GameLinkTrail.PointLimit - 1_023, trail.PointCount);
        Assert.Equal(new GameLinkTrailPoint(0, 10), segment.Points[0]);
    }

    [Fact]
    public void World_and_save_names_match_without_regard_to_case()
    {
        var trail = new GameLinkTrail();
        trail.Add("World", "Save", 0, 0);

        Assert.True(trail.Add("WORLD", "save", 10, 0));

        Assert.Equal(2, Assert.Single(trail.Segments).Points.Count);
    }
}
