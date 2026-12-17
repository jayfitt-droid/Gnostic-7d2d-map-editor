using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Validate;

namespace MapEditor.Core.Tests;

public sealed class DeadEndTests
{
    private const int Size = 512;
    private const string Cap = "rwg_tile_oldwest_cap";
    private const string Straight = "rwg_tile_gateway_straight";
    private static readonly PrefabLibrary Library = PrefabLibrary.Of(
        new[] { Cap, Straight }.Select(name =>
            new PrefabInfo(name, "RWGTiles", new Int3(150, 22, 150), -12, 1, 0, ["streettile"], null)));

    [Fact]
    public void A_lone_tile_has_one_dead_end_at_each_exit()
    {
        var world = TestWorlds.Flat(Size);
        world.Roads = new Grid<byte>(Size, Size);
        var tile = PlaceTile(world, Straight, 150, 150, 0);

        Assert.Equal(new[] { new DeadEnd(tile, 0, 225, 299), new DeadEnd(tile, 2, 225, 150) },
            DeadEnds.Find(world, Library));
    }

    [Fact]
    public void A_neighbour_within_one_metre_covers_the_facing_exit()
    {
        var world = TestWorlds.Flat(Size);
        var south = PlaceTile(world, Straight, 150, 150, 0);
        var north = PlaceTile(world, Straight, 151, 301, 0);

        Assert.Equal(new[] { new DeadEnd(south, 2, 225, 150), new DeadEnd(north, 0, 226, 450) },
            DeadEnds.Find(world, Library));
    }

    [Fact]
    public void Only_an_exit_facing_a_closed_side_is_blocked()
    {
        var world = TestWorlds.Flat(Size);
        var straight = PlaceTile(world, Straight, 150, 150, 0);
        var east = PlaceTile(world, Straight, 300, 150, 0);
        var cap = PlaceTile(world, Cap, 151, 301, 2);

        Assert.Equal(new[]
        {
            new DeadEnd(straight, 0, 225, 299, cap),
            new DeadEnd(straight, 2, 225, 150),
            new DeadEnd(east, 0, 375, 299),
            new DeadEnd(east, 2, 375, 150),
            new DeadEnd(cap, 0, 226, 450),
        }, DeadEnds.Find(world, Library));
    }

    [Fact]
    public void Road_paint_in_front_of_a_blocked_exit_does_not_cover_it()
    {
        var world = TestWorlds.Flat(Size);
        var straight = PlaceTile(world, Straight, 150, 150, 0);
        var cap = PlaceTile(world, Cap, 150, 300, 2);
        var roads = world.Roads = new Grid<byte>(Size, Size);
        for (int z = 300; z <= 305; z++)
            roads[225, z] = (byte)RoadType.Asphalt;

        Assert.Contains(new DeadEnd(straight, 0, 225, 299, cap), DeadEnds.Find(world, Library));
    }

    [Fact]
    public void A_road_strip_in_front_of_the_exit_covers_it()
    {
        var world = TestWorlds.Flat(Size);
        PlaceTile(world, Cap, 150, 150, 0);
        var roads = world.Roads = new Grid<byte>(Size, Size);
        for (int z = 130; z <= 149; z++)
            roads[231, z] = (byte)RoadType.Gravel;

        Assert.Empty(DeadEnds.Find(world, Library));
    }

    [Fact]
    public void Paint_under_the_tile_or_beyond_the_probe_does_not_cover_an_exit()
    {
        var world = TestWorlds.Flat(Size);
        var tile = PlaceTile(world, Cap, 150, 150, 0);
        var roads = world.Roads = new Grid<byte>(Size, Size);
        roads[225, 150] = (byte)RoadType.Asphalt;
        roads[225, 143] = (byte)RoadType.Asphalt;
        roads[232, 149] = (byte)RoadType.Asphalt;

        Assert.Equal(new DeadEnd(tile, 2, 225, 150), Assert.Single(DeadEnds.Find(world, Library)));
    }

    [Fact]
    public void Generated_highway_covers_the_exits_it_joins()
    {
        var world = TestWorlds.Flat(1024);
        var south = PlaceTile(world, Straight, 220, 110, 0);
        var north = PlaceTile(world, Straight, 220, 740, 0);

        var result = HighwayStage.Run(world, new HighwayOptions { Wiggle = 0, JoinUp = false }, [],
            Library, RwgMixer.Empty, [], new EditSession("Highways", world), cancel: TestContext.Current.CancellationToken);

        Assert.Single(result.Added, road => road.Kind == HighwayKind.Highway);
        Assert.Equal(new[] { new DeadEnd(south, 2, 295, 110), new DeadEnd(north, 0, 295, 889) },
            DeadEnds.Find(world, Library));
    }

    [Fact]
    public void A_world_without_road_pixels_still_has_dead_ends()
    {
        var world = TestWorlds.Flat(Size);
        var tile = PlaceTile(world, Cap, 150, 150, 0);

        Assert.Null(world.Roads);
        Assert.Equal(new DeadEnd(tile, 2, 225, 150), Assert.Single(DeadEnds.Find(world, Library)));
    }

    [Fact]
    public void A_river_path_in_front_of_the_exit_does_not_cover_it()
    {
        var world = TestWorlds.Flat(Size);
        var tile = PlaceTile(world, Cap, 150, 150, 0);
        var roads = world.Roads = new Grid<byte>(Size, Size);
        for (int z = 130; z <= 149; z++)
            roads[225, z] = (byte)RoadType.Water;

        Assert.Equal(new DeadEnd(tile, 2, 225, 150), Assert.Single(DeadEnds.Find(world, Library)));
    }

    [Fact]
    public void An_exit_facing_out_of_the_map_is_skipped()
    {
        var world = TestWorlds.Flat(Size);
        PlaceTile(world, Cap, 150, 0, 0);

        Assert.Empty(DeadEnds.Find(world, Library));
    }

    [Fact]
    public void A_tile_outside_the_map_facing_in_is_skipped()
    {
        var world = TestWorlds.Flat(Size);
        var west = PlaceTile(world, Straight, -150, 150, 1);

        Assert.DoesNotContain(DeadEnds.Find(world, Library), e => e.Tile == west);
    }

    [Fact]
    public void Exits_follow_the_tiles_rotation()
    {
        var world = TestWorlds.Flat(Size);
        var tile = PlaceTile(world, Straight, 150, 150, 1);

        Assert.Equal(new[] { new DeadEnd(tile, 1, 299, 225), new DeadEnd(tile, 3, 150, 225) },
            DeadEnds.Find(world, Library));
    }

    [Fact]
    public void An_old_west_town_with_only_internal_exits_has_no_dead_ends()
    {
        var world = TestWorlds.Flat(Size);
        PlaceTile(world, Cap, 150, 150, 3);
        PlaceTile(world, Cap, 300, 150, 1);

        Assert.Single(Assert.Single(HighwayStage.ReadTowns(world, Library, RwgMixer.Empty, [])).Exits);
        Assert.Empty(DeadEnds.Find(world, Library));
    }

    [Fact]
    public void An_unknown_tile_is_skipped()
    {
        var world = TestWorlds.Flat(Size);
        PlaceTile(world, Cap, 150, 150, 0);
        var partialLibrary = PrefabLibrary.Of([Library.Find(Straight)!]);

        Assert.Empty(DeadEnds.Find(world, partialLibrary));
        Assert.Empty(DeadEnds.Find(world, PrefabLibrary.Empty));
    }

    [Fact]
    public void Validate_warns_at_the_exit_cell()
    {
        var world = TestWorlds.Flat(Size);
        PlaceTile(world, Cap, 150, 150, 0);

        var issue = Assert.Single(WorldValidator.Validate(world, Library), issue => issue.Message.Contains("dead end"));
        Assert.Equal((IssueSeverity.Warning, 225, 150), (issue.Severity, issue.X, issue.Z));
        Assert.Contains("south edge", issue.Message);
        Assert.Null(issue.Fix);
    }

    [Fact]
    public void Validate_names_the_tile_blocking_the_exit()
    {
        var world = TestWorlds.Flat(Size);
        PlaceTile(world, Straight, 150, 150, 0);
        PlaceTile(world, Cap, 150, 300, 2);

        var issue = Assert.Single(WorldValidator.Validate(world, Library), issue => issue.Message.Contains("closed side of"));
        Assert.Equal((IssueSeverity.Warning, 225, 299), (issue.Severity, issue.X, issue.Z));
        Assert.Equal($"{Straight}: the street ends at its north edge. It meets the closed side of {Cap}, so it is a dead end.",
            issue.Message);
        Assert.Null(issue.Fix);
    }

    private static PrefabInstance PlaceTile(World world, string name, int x, int z, int turns)
    {
        var tile = new PrefabInstance
        {
            Name = name,
            Position = new Int3(world.GridToWorld(x), 40, world.GridToWorld(z)),
            Rotation = TownGenerator.TileRotation(Library.Find(name)!, turns),
        };
        world.Prefabs.Add(tile);
        return tile;
    }
}
