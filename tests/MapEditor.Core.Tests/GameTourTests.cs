using MapEditor.Core.GameData;
using MapEditor.Core.GameLink;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Validate;

namespace MapEditor.Core.Tests;

public sealed class GameTourTests
{
    private static PrefabInfo Info(string name, int tier = 0) => new(name, "", new Int3(20, 10, 20), 0, 0, tier, [], null);

    private static PrefabInstance Place(World world, string name, int x, int z, int rotation = 0)
    {
        var prefab = new PrefabInstance { Name = name, Position = new Int3(x, 0, z), Rotation = rotation };
        world.Prefabs.Add(prefab);
        return prefab;
    }

    [Fact]
    public void Traders_include_flagged_and_named_traders_and_stand_in_front_of_them()
    {
        var world = TestWorlds.Blank(256, name: "Test world");
        var flagged = Info("outpost") with { TraderArea = true, HasDifficultyTier = false };
        var named = Info("trader_test", 5);
        Place(world, flagged.Name, -30, 20, rotation: 1);
        Place(world, named.Name, 40, 0);
        Place(world, "shop", -10, -40);
        var library = PrefabLibrary.Of([flagged, named, Info("shop")]);

        var stops = GameTour.Build(world, library, TourList.Traders);

        Assert.Equal(new[] { "outpost", "trader_test" }, stops.Select(s => s.Name));
        var stop = stops[0];
        // Rotation 1 turns the front west: stand west of the footprint (98..118), looking east.
        Assert.Equal((98 - GameTour.PoiStandoff, 158, (Facing?)Facing.E), stop.StandingCell);
        Assert.Equal((108, 158), (stop.X, stop.Z));
        Assert.Equal("Unknown tier | 20 W, 30 N", stop.Detail);
    }

    [Fact]
    public void An_unknown_trader_is_listed_without_game_data()
    {
        var world = TestWorlds.Blank(256, name: "Test world");
        Place(world, "Trader_missing", -20, 30);
        Place(world, "shop_missing", 0, 0);

        var stop = Assert.Single(GameTour.Build(world, PrefabLibrary.Empty, TourList.Traders));

        Assert.Equal("Trader_missing", stop.Name);
        Assert.Equal("Unknown tier | 20 W, 30 N", stop.Detail);
        Assert.Equal((108, 158), (stop.X, stop.Z));
        // With no front known, the south side comes first.
        Assert.Equal((108, 158 - GameTour.PoiStandoff, (Facing?)Facing.N), stop.StandingCell);
    }

    [Fact]
    public void Tier_five_requires_a_known_tier_and_excludes_traders()
    {
        var world = TestWorlds.Blank(256, name: "Test world");
        foreach (string name in new[] { "tier_five", "tier_four", "trader_test", "flagged", "unset", "unknown" })
            Place(world, name, 0, 0);
        var library = PrefabLibrary.Of(
        [
            Info("tier_five", 5), Info("tier_four", 4), Info("trader_test", 5),
            Info("flagged", 5) with { TraderArea = true }, Info("unset", 5) with { HasDifficultyTier = false },
        ]);

        var stop = Assert.Single(GameTour.Build(world, library, TourList.Tier5Pois));
        Assert.Equal("tier_five", stop.Name);
        Assert.StartsWith("Tier 5", stop.Detail);
    }

    [Fact]
    public void A_rotated_non_square_poi_uses_its_swapped_width_and_depth()
    {
        var world = TestWorlds.Blank(256, name: "Test world");
        var info = Info("wide_poi", 5) with { Size = new Int3(20, 10, 40) };
        Place(world, info.Name, 0, 0, rotation: 1);

        var stop = Assert.Single(GameTour.Build(world, PrefabLibrary.Of([info]), TourList.Tier5Pois));

        // The footprint is 40 x 20 (128..168, 128..148), and its front faces west.
        Assert.Equal((148, 138), (stop.X, stop.Z));
        Assert.Equal((128 - GameTour.PoiStandoff, 138, (Facing?)Facing.E), stop.StandingCell);
    }

    [Fact]
    public void A_poi_with_a_flooded_front_uses_the_next_clear_side()
    {
        var world = TestWorlds.Blank(256, name: "Test world");
        var info = Info("wide_poi", 5) with { Size = new Int3(20, 10, 40) };
        Place(world, info.Name, 0, 0, rotation: 1);
        world.Water = new Grid<byte>(world.Size, world.Size);
        world.Water[128 - GameTour.PoiStandoff, 138] = 10;

        var stop = Assert.Single(GameTour.Build(world, PrefabLibrary.Of([info]), TourList.Tier5Pois));

        // After the front (west) come north, east and south.
        Assert.Equal((148, 147 + GameTour.PoiStandoff, (Facing?)Facing.S), stop.StandingCell);
    }

    [Fact]
    public void A_poi_in_front_of_the_front_side_moves_the_player_to_the_next_side()
    {
        var world = TestWorlds.Blank(256, name: "Test world");
        var poi = Info("tier_five", 5);
        var neighbour = Info("neighbour");
        Place(world, poi.Name, 0, 0);
        Place(world, neighbour.Name, 0, 20 + GameTour.PoiStandoff - 2);

        var stop = Assert.Single(GameTour.Build(world, PrefabLibrary.Of([poi, neighbour]), TourList.Tier5Pois));

        // The front faces north, where the neighbour stands: the next side is east.
        Assert.Equal((147 + GameTour.PoiStandoff, 138, (Facing?)Facing.W), stop.StandingCell);
    }

    [Fact]
    public void A_poi_with_no_clear_side_uses_the_picture_point()
    {
        var world = TestWorlds.Blank(256, name: "Test world");
        var info = Info("tier_five", 5);
        var prefab = Place(world, info.Name, 0, 0);
        world.Water = new Grid<byte>(world.Size, world.Size);
        world.Water[138, 147 + GameTour.PoiStandoff] = 10;
        world.Water[128 - GameTour.PoiStandoff, 138] = 10;
        world.Water[138, 128 - GameTour.PoiStandoff] = 10;
        world.Water[147 + GameTour.PoiStandoff, 138] = 10;
        var picture = GameLinkPicture.ForPrefab(world, prefab, info);

        var stop = Assert.Single(GameTour.Build(world, PrefabLibrary.Of([info]), TourList.Tier5Pois));

        Assert.Equal((world.WorldToGrid(picture.StandingPoint.X), world.WorldToGrid(picture.StandingPoint.Z),
            picture.StandingFacing), stop.StandingCell);
    }

    [Fact]
    public void A_poi_on_a_street_tile_stands_on_the_street_in_front()
    {
        var world = TestWorlds.Blank(256, name: "Test world");
        var tile = Info("rwg_tile_test") with { Size = new Int3(150, 1, 150) };
        var poi = Info("town_poi", 5);
        Place(world, tile.Name, -75, -75);
        Place(world, poi.Name, -73, 0);
        var library = PrefabLibrary.Of([tile, poi]);

        var stop = Assert.Single(GameTour.Build(world, library, TourList.Tier5Pois));

        // North of the POI (55..75, 128..148), still on the street tile, not west of it outside the town.
        Assert.Equal((65, 147 + GameTour.PoiStandoff, (Facing?)Facing.S), stop.StandingCell);
    }

    [Theory]
    [InlineData(0, Facing.N)]
    [InlineData(69, Facing.E)]
    [InlineData(-60, Facing.NW)]
    [InlineData(359, Facing.N)]
    public void Spawn_uses_its_cell_and_clockwise_yaw(float rotation, Facing facing)
    {
        var world = TestWorlds.Blank(256, name: "Test world");
        world.Spawns.Add(new SpawnPoint { X = -4.25f, Z = 12.75f, RotationY = rotation });

        var stop = Assert.Single(GameTour.Build(world, PrefabLibrary.Empty, TourList.SpawnPoints));
        Assert.Equal("Spawn point 1", stop.Name);
        Assert.Equal("5 W, 12 N", stop.Detail);
        Assert.Equal((123, 140), (stop.X, stop.Z));
        Assert.Equal((123, 140, (Facing?)facing), stop.StandingCell);
    }

    [Fact]
    public void Towns_share_the_statistics_grouping_and_try_the_next_clear_edge()
    {
        var world = TestWorlds.Blank(256, name: "Test world");
        const string tile = "rwg_tile_test";
        var library = PrefabLibrary.Of([Info(tile), Info("shop")]);
        Place(world, tile, 0, 0);
        Place(world, tile, 21, 1); // A one-metre gap with an overlapping edge.
        Place(world, tile, 41, 21); // Corner contact only.
        Place(world, "shop", -20, 0); // Blocks the west edge of the first town.
        world.Water = new Grid<byte>(world.Size, world.Size);
        world.Water[148, 127] = 10;

        var stops = GameTour.Build(world, library, TourList.Towns);

        Assert.Equal(2, stops.Count);
        Assert.Equal(WorldStatistics.Measure(world, BiomeTable.Vanilla, library).Towns, stops.Count);
        var town = Assert.Single(stops, s => s.Name == "Town 1");
        Assert.Equal("2 street tiles", town.Detail);
        Assert.Equal((148, 138), (town.X, town.Z));
        Assert.Equal((148, 149, (Facing?)Facing.S), town.StandingCell);
        var other = Assert.Single(stops, s => s.Name == "Town 2");
        Assert.Equal("1 street tile", other.Detail);
        Assert.Equal((179, 148, (Facing?)Facing.N), other.StandingCell);
    }

    [Fact]
    public void A_town_uses_its_east_edge_and_faces_west_when_the_other_edges_are_blocked()
    {
        var world = TestWorlds.Blank(256, name: "Test world");
        Place(world, "rwg_tile_test", 0, 0);
        Place(world, "shop", -20, 0);
        var library = PrefabLibrary.Of([Info("rwg_tile_test"), Info("shop")]);
        world.Water = new Grid<byte>(world.Size, world.Size);
        world.Water[138, 127] = 10;
        world.Water[138, 148] = 10;

        var stop = Assert.Single(GameTour.Build(world, library, TourList.Towns));

        Assert.Equal((148, 138, (Facing?)Facing.W), stop.StandingCell);
    }

    [Fact]
    public void Unknown_street_tiles_group_and_town_numbers_follow_the_walking_order()
    {
        var world = TestWorlds.Blank(1024, name: "Test world");
        Place(world, "rwg_tile_isolated", 250, -250);
        Place(world, "rwg_tile_first", -400, 250);
        Place(world, "rwg_tile_second", -249, 250);

        var stops = GameTour.Build(world, PrefabLibrary.Empty, TourList.Towns);

        Assert.Equal(2, WorldStatistics.Measure(world, BiomeTable.Vanilla, PrefabLibrary.Empty).Towns);
        Assert.Collection(stops,
            first =>
            {
                Assert.Equal("Town 1", first.Name);
                Assert.Equal("2 street tiles", first.Detail);
                Assert.Equal((262, 761, (Facing?)Facing.N), first.StandingCell);
            },
            second =>
            {
                Assert.Equal("Town 2", second.Name);
                Assert.Equal("1 street tile", second.Detail);
            });
    }

    [Fact]
    public void Greedy_order_starts_near_north_west_and_uses_the_previous_stop()
    {
        var world = TestWorlds.Blank(101, name: "Test world");
        foreach (var (x, z) in new[] { (0, 77), (25, 89), (10, 90), (0, 100) })
            world.Spawns.Add(new SpawnPoint { X = world.GridToWorld(x), Z = world.GridToWorld(z) });

        var stops = GameTour.Build(world, PrefabLibrary.Empty, TourList.SpawnPoints);

        Assert.Equal(new[] { "Spawn point 4", "Spawn point 3", "Spawn point 2", "Spawn point 1" },
            stops.Select(s => s.Name));
    }

    [Fact]
    public void Equal_distances_break_ties_by_z_then_x()
    {
        var world = TestWorlds.Blank(101, name: "Test world");
        // (14, 98) and (10, 90) are equally far from the north-west corner.
        foreach (var (x, z) in new[] { (14, 98), (10, 90), (10, 90), (13, 86), (7, 86) })
            world.Spawns.Add(new SpawnPoint { X = world.GridToWorld(x), Z = world.GridToWorld(z) });

        var stops = GameTour.Build(world, PrefabLibrary.Empty, TourList.SpawnPoints);

        Assert.Equal(new[] { "Spawn point 2", "Spawn point 3", "Spawn point 5", "Spawn point 4", "Spawn point 1" },
            stops.Select(s => s.Name));
    }

    [Fact]
    public void Stops_at_the_same_location_are_ordered_by_name()
    {
        var world = TestWorlds.Blank(256, name: "Test world");
        Place(world, "trader_z", 0, 0);
        Place(world, "trader_a", 0, 0);
        var library = PrefabLibrary.Of([Info("trader_z"), Info("trader_a")]);

        var stops = GameTour.Build(world, library, TourList.Traders);

        Assert.Equal(new[] { "trader_a", "trader_z" }, stops.Select(s => s.Name));
    }

    [Fact]
    public void Town_uses_its_centre_when_no_edge_is_clear()
    {
        var world = TestWorlds.Blank(20, name: "Test world");
        Place(world, "rwg_tile_test", -10, -10);
        var library = PrefabLibrary.Of([Info("rwg_tile_test")]);

        var stop = Assert.Single(GameTour.Build(world, library, TourList.Towns));

        Assert.Equal((10, 10, (Facing?)null), stop.StandingCell);
    }

    [Fact]
    public void Off_map_spawn_is_listed_without_a_teleport_destination()
    {
        var world = TestWorlds.Blank(256, name: "Test world");
        world.Spawns.Add(new SpawnPoint { X = -200 });

        var stop = Assert.Single(GameTour.Build(world, PrefabLibrary.Empty, TourList.SpawnPoints));

        Assert.False(stop.CanTeleport);
        Assert.Null(TourStepper.AdjacentStop([stop], -1, next: true));
    }

    [Fact]
    public void Empty_world_has_no_stops_and_issues_are_built_separately()
    {
        var world = TestWorlds.Blank(256, name: "Test world");
        foreach (var list in Enum.GetValues<TourList>())
            Assert.Empty(GameTour.Build(world, PrefabLibrary.Empty, list));

        world.Spawns.Add(new SpawnPoint());
        Assert.Empty(GameTour.Build(world, PrefabLibrary.Empty, TourList.Issues));
    }

    [Fact]
    public void Stepper_skips_the_same_stop_and_rows_without_destinations()
    {
        var invalid = new TourStop("Outside the world", "", -1, -1, (-1, -1, null)) { CanTeleport = false };
        var first = new TourStop("First", "", 1, 1, (1, 1, Facing.N));
        var samePlace = first with { Name = "Same place", X = 0, StandingCell = (1, 1, Facing.W) };
        var last = new TourStop("Last", "", 2, 2, (2, 2, Facing.N));
        TourStop[] stops = [invalid, first, samePlace, last];

        Assert.Null(TourStepper.AdjacentStop([], -1, next: true));
        Assert.Same(first, TourStepper.AdjacentStop(stops, -1, next: true));
        Assert.Null(TourStepper.AdjacentStop(stops, -1, next: false));
        Assert.Same(last, TourStepper.AdjacentStop(stops, 1, next: true));
        Assert.Same(samePlace, TourStepper.AdjacentStop(stops, 3, next: false));
        Assert.Null(TourStepper.AdjacentStop(stops, 2, next: false));
        Assert.Null(TourStepper.AdjacentStop(stops, 3, next: true));
    }
}
