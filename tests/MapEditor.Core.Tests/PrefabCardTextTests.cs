using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public class PrefabCardTextTests
{
    private static readonly PrefabInfo Farm = new("farm_05", "POIs", new Int3(60, 20, 42), -3, 2, 3, ["rural", "farm"], null);

    private static PrefabFact Row(PrefabCardFacts facts, PrefabFactKind kind) => Assert.Single(facts.Rows, row => row.Kind == kind);

    [Fact]
    public void Placed_prefab_has_a_row_for_each_fact()
    {
        var facts = PrefabCardText.Placed(Farm, new PrefabSpot(-2364, 48, 562, 3), [], riders: 0);

        Assert.Equal(
            [
                new(PrefabFactKind.Footprint, "Footprint", "42 × 60 m"),
                new(PrefabFactKind.Facing, "Facing", "West", "Rotation 3", -90),
                new(PrefabFactKind.Position, "Position", "2364 W, 562 N", "Y 48"),
                new(PrefabFactKind.Tags, "Tags", "rural, farm"),
                new(PrefabFactKind.Zoning, "Zoning", "None"),
            ], facts.Rows);
        Assert.Equal("", facts.Note);
        Assert.Equal("", facts.Warning);
    }

    [Theory]
    [InlineData(2, "North", 0)]
    [InlineData(3, "West", -90)]
    [InlineData(0, "South", -180)]
    [InlineData(1, "East", -270)]
    public void Facing_follows_the_front_and_turns_the_icon(int rotation, string facing, int angle)
    {
        var row = Row(PrefabCardText.Placed(Farm, new PrefabSpot(0, 40, 0, rotation), [], 0), PrefabFactKind.Facing);
        Assert.Equal((facing, $"Rotation {rotation}", angle), (row.Value, row.Extra, row.Angle));
    }

    [Fact]
    public void A_row_reads_as_its_label_and_values()
    {
        var facts = PrefabCardText.Placed(Farm, new PrefabSpot(0, 40, 0, 3), [], 0);
        Assert.Equal("Facing: West, Rotation 3", Row(facts, PrefabFactKind.Facing).ToString());
        Assert.Equal("Zoning: None", Row(facts, PrefabFactKind.Zoning).ToString());
    }

    [Fact]
    public void The_games_own_none_reads_the_same_as_no_zoning() =>
        Assert.Equal("None", Row(PrefabCardText.Unplaced(Farm with { Zoning = ["none"] }), PrefabFactKind.Zoning).Value);

    [Theory]
    [InlineData(2364, 562, "2364 E, 562 N")]
    [InlineData(-1, -1012, "1 W, 1012 S")]
    [InlineData(0, 0, "0 E, 0 N")]
    public void Position_names_the_side_of_the_map(int x, int z, string expected) =>
        Assert.Equal(expected, PrefabCardText.Where(new PrefabSpot(x, 48, z, 0)));

    [Theory]
    [InlineData(0, "")]
    [InlineData(1, "1 prefab on it moves with it.")]
    [InlineData(3, "3 prefabs on it move with it.")]
    public void Riders_are_a_note(int riders, string expected) =>
        Assert.Equal(expected, PrefabCardText.Placed(Farm, new PrefabSpot(0, 40, 0, 0), [], riders).Note);

    [Fact]
    public void Problems_are_one_warning() =>
        Assert.Equal("Warning: overlaps farm_01, 12% under water",
            PrefabCardText.Placed(Farm, new PrefabSpot(0, 40, 0, 0), ["overlaps farm_01", "12% under water"], 0).Warning);

    [Fact]
    public void Unplaced_prefab_has_no_place_on_the_map()
    {
        var facts = PrefabCardText.Unplaced(Farm with { Tags = [], Zoning = ["rural", "wilderness"] });
        Assert.Equal([PrefabFactKind.Footprint, PrefabFactKind.Tags, PrefabFactKind.Zoning], facts.Rows.Select(row => row.Kind));
        Assert.Equal(["60 × 42 m", "None", "rural, wilderness"], facts.Rows.Select(row => row.Value));
    }

    [Fact]
    public void Group_shows_pieces_size_ground_and_riders()
    {
        Assert.Equal(["Pieces 181", "Size 788 × 569 m", "Ground 48 m", "On the group 1 prefab"],
            PrefabCardText.Group(181, 788, 569, 48, 1).Rows.Select(row => $"{row.Label} {row.Value}"));
        Assert.DoesNotContain(PrefabCardText.Group(181, 788, 569, 48, 0).Rows, row => row.Kind == PrefabFactKind.OnGroup);
    }

    [Fact]
    public void Unknown_prefab_has_only_a_note()
    {
        Assert.Empty(PrefabCardText.Unknown.Rows);
        Assert.Contains("can only be replaced or deleted", PrefabCardText.Unknown.Note);
    }
}
