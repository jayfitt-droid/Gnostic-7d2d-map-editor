using System.Numerics;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Validate;

namespace MapEditor.Core.Tests;

/// <summary>How the road stage and the dead-end check read a placed POI group (#801) and airport tiles (#813).</summary>
public sealed class PlacedGroupTownTests
{
    private const int Size = 2048;
    private const string Gateway = "rwg_tile_gateway_straight", AirportGateway = "rwg_tile_gateway_straight_airport";
    private const string Crossing = "rwg_tile_downtown_intersection", Straight = "rwg_tile_downtown_straight", Cap = "rwg_tile_downtown_cap";
    private const string Taxiway = "rwg_tile_airport_taxiway_straight", Hangars = "rwg_tile_airport_hangars_cap_01", Block = "rwg_tile_test_block";
    private const string ModRunway = "rwg_tile_mymod_Runway2_straight", ModTaxiway = "rwg_tile_mymod_straight_taxiway";
    private static readonly PrefabLibrary Library = PrefabLibrary.Of(
        new[] { Gateway, AirportGateway, Crossing, Straight, Cap, Taxiway, Hangars, Block, ModRunway, ModTaxiway }.Select(name =>
            new PrefabInfo(name, "RWGTiles", new Int3(150, 22, 150), -12, 0, 0, ["streettile"], null)));

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>A piece at a corner in the group, its street turned clockwise by <paramref name="turns"/>.</summary>
    private static PoiGroupPiece Piece(string name, int x, int z, int turns = 0) =>
        new(name, new Int3(x, 40, z), TownGenerator.TileRotation(Library.Find(name)!, turns));

    /// <summary>
    /// An airport 830 m wide and 300 m deep. Its gateway leads out at the west. The crossing leads out at the north,
    /// east and west. The second gateway only faces gaps that the group's site closes.
    /// </summary>
    private static PoiGroupPiece[] Airport(string gateway = AirportGateway) =>
    [
        Piece(gateway, 0, 0, 1), Piece(Taxiway, 150, 0), Piece(Hangars, 300, 0), Piece(Crossing, 150, 150),
        Piece(Gateway, 490, 0, 1), Piece(Block, 680, 0),
    ];

    private static PlacedPoiGroup Place(World world, int x, int z, int turn, params PoiGroupPiece[] pieces)
    {
        PoiGroupPlacement placed = null!;
        Assert.True(new EditRunner(new UndoStack()).Run(world, "Place", s => placed = new PoiGroupPlacer(world, Library)
            .Place(new PoiGroup(new PoiGroupFile("rwg_group_test.xml", "Test", pieces), Library), x, z, turn, s)));
        return Assert.IsType<PlacedPoiGroup>(placed.Placed[0].Group);
    }

    private static PrefabInstance Loose(World world, string name, int x, int z, int turns = 0)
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

    private static List<HighwayStage.Town> Towns(World world, params TownSite[] sites) =>
        HighwayStage.ReadTowns(world, Library, RwgMixer.Empty, sites);

    private static RoadPlan Plan(World world, RoadPlan? previous = null) =>
        HighwayStage.Plan(world, new HighwayOptions { Wiggle = 0, Bridges = false }, Library, RwgMixer.Empty, [], cancel: Cancel, previous: previous);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void A_group_is_one_town_that_roads_join_at_its_outer_gateway(int turn)
    {
        var world = TestWorlds.Flat(Size);
        Place(world, 1003, 1007, turn, Airport());

        var town = Assert.Single(Towns(world));
        Assert.Equal(6, town.Tiles.Count);
        Assert.True(town.SpawnGateway);
        var exit = Assert.Single(town.Exits);
        Assert.True(exit.Tile.Gateway);
        Assert.Equal((3 - turn) & 3, exit.Dir);
        // A drag onto a tile without a street hits the town too.
        Assert.All(town.Tiles, t => Assert.Equal(0, HighwayStage.HitTown([town], new(t.Rect.X0 + 75, t.Rect.Z0 + 75))));
    }

    [Fact]
    public void A_group_without_an_outer_gateway_uses_its_other_outer_streets()
    {
        var world = TestWorlds.Flat(Size);
        Place(world, 1000, 1000, 0, Airport(Straight));

        var town = Assert.Single(Towns(world));
        Assert.False(town.SpawnGateway);
        Assert.Equal([(0, false), (1, false), (3, false), (3, false)],
            town.Exits.Select(e => (e.Dir, e.Tile.Gateway)).Order());
    }

    [Fact]
    public void Loose_runway_taxiway_and_airport_tiles_have_no_exits()
    {
        var world = TestWorlds.Flat(Size);
        foreach (var (name, i) in new[] { Taxiway, Hangars, ModRunway, ModTaxiway }.Select((n, i) => (n, i)))
            Loose(world, name, 150 + 300 * i, 300);
        Assert.Empty(Towns(world));
        Assert.Empty(DeadEnds.Find(world, Library));

        // The airport's gateway is a street. A tile beside it with no known street covers that exit.
        Loose(world, AirportGateway, 600, 900, 1);
        Loose(world, Taxiway, 750, 900);
        var exit = Assert.Single(Assert.Single(Towns(world)).Exits);
        Assert.Equal(3, exit.Dir);
        Assert.Equal(3, Assert.Single(DeadEnds.Find(world, Library)).Dir);
    }

    [Theory]
    [InlineData(Taxiway)]
    [InlineData(Hangars)]
    [InlineData(ModRunway)]
    [InlineData(ModTaxiway)]
    [InlineData(Block)]
    public void A_tile_with_no_known_street_has_no_street_exits(string name)
    {
        for (int north = 0; north < 4; north++)
            for (int rotation = 0; rotation < 4; rotation++)
                Assert.Equal(0, HighwayStage.StreetExits(Library.Find(name)! with { RotationToFaceNorth = north }, rotation));
    }

    /// <summary>The exits (N, E, S, W = 1, 2, 4, 8) at prefab rotations 0 to 3, which turn the tile counter-clockwise.</summary>
    [Theory]
    [InlineData(AirportGateway, 5, 10, 5, 10)]
    [InlineData(Straight, 5, 10, 5, 10)]
    [InlineData("rwg_tile_downtown_t", 7, 11, 13, 14)]
    [InlineData(Crossing, 15, 15, 15, 15)]
    [InlineData(Cap, 4, 2, 1, 8)]
    [InlineData("rwg_tile_downtown_corner", 6, 3, 9, 12)]
    public void Street_exits_turn_with_the_tile(string name, params int[] expected)
    {
        var tile = Library.Find(Straight)! with { Name = name };
        for (int north = 0; north < 4; north++)
            for (int rotation = 0; rotation < 4; rotation++)
                // A tile that faces north at another rotation has its streets turned by as much.
                Assert.Equal(expected[(rotation + north) & 3], HighwayStage.StreetExits(tile with { RotationToFaceNorth = north }, rotation));
    }

    [Fact]
    public void Groups_and_towns_that_touch_stay_separate()
    {
        var world = TestWorlds.Flat(Size);
        var pair = new[] { Piece(Crossing, 0, 0), Piece(Crossing, 150, 0) };
        var west = Place(world, 750, 975, 0, pair);
        var east = Place(world, 1050, 975, 0, pair);
        Loose(world, Crossing, 1200, 900);

        var towns = Towns(world);
        Assert.Equal([0, 1, 2], towns.Select(t => t.Id));
        towns = [.. towns.OrderBy(t => t.Centre.X)];
        Assert.Equal([west.Id, east.Id, null], towns.Select(t => t.Tiles[0].Group?.Id));
        Assert.Equal([2, 2, 1], towns.Select(t => t.Tiles.Count));
        // No exit is open where they touch.
        Assert.Equal([0, 0, 2, 2, 3], towns[0].Exits.Select(e => e.Dir).Order());
        Assert.Equal([0, 0, 2, 2], towns[1].Exits.Select(e => e.Dir).Order());
        Assert.Equal([0, 1, 2], towns[2].Exits.Select(e => e.Dir).Order());
    }

    [Fact]
    public void A_group_whose_street_runs_into_a_town_needs_no_road_to_it()
    {
        var world = TestWorlds.Flat(Size);
        // The group's west gateway meets the town's. Its north gateway is open.
        Place(world, 1050, 975, 0, Piece(Gateway, 0, 0, 1), Piece(Gateway, 150, 0));
        Loose(world, Gateway, 750, 900, 1);
        var pair = Towns(world);
        Assert.Equal(2, pair.Count);
        Assert.Equal([pair[1]], pair[0].Touching);
        Assert.Equal([pair[0]], pair[1].Touching);
        Assert.Empty(Plan(world).Roads);

        Loose(world, Gateway, 300, 1500);
        var plan = Plan(world);
        Assert.NotEmpty(plan.Roads);
        Assert.Empty(plan.Unconnected);
        var exits = Towns(world).SelectMany(t => t.Exits).ToLookup(e => e.Point, e => e.Tile.Town.Centre);
        Assert.DoesNotContain(plan.Roads, r => r.StartsAtTown && r.EndsAtTown
            && exits[r.Line[0].ToVector()].Concat(exits[r.Line[^1].ToVector()]).All(c => c.X > 500));
    }

    [Fact]
    public void A_group_with_its_only_street_against_a_town_gets_no_note()
    {
        var world = TestWorlds.Flat(Size);
        Place(world, 1050, 975, 0, Piece(Cap, 0, 0, 1));
        Loose(world, Gateway, 825, 900, 1);
        Loose(world, Gateway, 300, 1500);

        Assert.Equal(2, Towns(world).Count);
        Assert.DoesNotContain(Plan(world).Notes, n => n.Contains("POI group"));
    }

    [Fact]
    public void A_group_without_an_outer_street_is_no_town_and_the_plan_says_so()
    {
        var world = TestWorlds.Flat(Size);
        Loose(world, Gateway, 300, 300);
        Loose(world, Gateway, 300, 900);
        Place(world, 1300, 700, 0, Piece(Cap, 0, 0, 3), Piece(Cap, 150, 0, 1));

        Assert.All(Towns(world), t => Assert.Null(t.Tiles[0].Group));
        var plan = Plan(world);
        Assert.Contains("1 placed POI group has no street exit on the outer edge, so no road goes there.", plan.Notes);
        Assert.Empty(plan.Unconnected);

        world.Prefabs.RemoveAll(p => p.Group is not null);
        Assert.DoesNotContain(Plan(world).Notes, n => n.Contains("POI group"));
    }

    [Fact]
    public void A_town_site_under_a_group_does_not_give_it_a_township()
    {
        var world = TestWorlds.Flat(Size);
        Place(world, 975, 975, 0, Piece(Gateway, 0, 0, 1));
        var mixer = RwgMixer.Parse(System.Xml.Linq.XDocument.Parse("""
            <rwgmixer><township name="town"><property name="spawn_gateway" value="false"/></township></rwgmixer>
            """), Size);
        var site = new TownSite { Township = "town", Cells = [[6, 6]] };

        Assert.True(Assert.Single(HighwayStage.ReadTowns(world, Library, mixer, [site])).SpawnGateway);
    }

    [Theory]
    [InlineData(0, 1000, 1000)]
    [InlineData(1, 1003, 1007)]
    [InlineData(2, 1006, 1001)]
    [InlineData(3, 1009, 1004)]
    public void A_built_road_ends_at_the_gateway_and_stays_off_the_site(int turn, int x, int z)
    {
        var world = TestWorlds.Flat(Size);
        Place(world, x, z, turn, Airport());
        Loose(world, Gateway, 150, 150);
        Loose(world, Gateway, 1750, 1750);
        var exit = Assert.Single(Assert.Single(Towns(world), t => t.Tiles[0].Group is not null).Exits);

        var plan = Plan(world);
        Assert.Empty(plan.Unconnected);
        Assert.Empty(plan.Notes);
        Assert.Contains(plan.Roads, r => r.StartsAtTown && r.Line[0].ToVector() == exit.Point || r.EndsAtTown && r.Line[^1].ToVector() == exit.Point);

        Assert.True(new EditRunner(new UndoStack()).Run(world, "Build", s =>
            HighwayStage.Build(world, plan, [], Library, RwgMixer.Empty, [], s, cancel: Cancel)));
        var sites = PlacedGroupSites.Read(world, Library);
        var roads = world.Roads!;
        for (int cz = 0; cz < Size; cz++)
            for (int cx = 0; cx < Size; cx++)
                // Only the road's end cap at the gateway is inside the site.
                if (roads[cx, cz] != 0 && sites.Contains(cx, cz))
                    Assert.True(Vector2.Distance(exit.Point, new(cx, cz)) <= HighwayStage.HighwayRadius + 1, $"Road in the group at {cx},{cz}");
        var ahead = exit.Point + HighwayStage.Outward(exit.Dir) * 5;
        Assert.NotEqual(0, roads[(int)ahead.X, (int)ahead.Y]);
        Assert.DoesNotContain(DeadEnds.Find(world, Library), e => e.Tile.Name == AirportGateway);
    }

    [Theory]
    [InlineData(false, 0, "Make a new road plan, or move the group.")]
    [InlineData(true, 0, "Move the group, or select the road and move or remove it.")]
    [InlineData(false, 70, "Make a new road plan, or move the group.")]
    [InlineData(false, 78, null)]
    [InlineData(false, 200, null)]
    public void A_group_put_on_a_planned_road_stops_the_build(bool pinned, int offset, string? advice)
    {
        var world = TestWorlds.Flat(Size);
        Loose(world, Gateway, 150, 900, 1);
        Loose(world, Gateway, 1750, 900, 1);
        var plan = Plan(world);
        var road = Assert.Single(plan.Roads);
        Assert.All(road.Line, p => Assert.Equal(road.Line[0].Z, p.Z, 1f));
        if (pinned) plan = plan with { Roads = [road with { Pinned = true }] };
        // A tile 150 m deep, its middle this far north of the road.
        Place(world, 1000, (int)road.Line[0].Z + offset, 0, Piece(Block, 0, 0));

        var before = (ushort[])world.Height.Data.Clone();
        var roads = new List<HighwayRoad>();
        Exception? error = null;
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        edits.Failed += (_, e) => error = e.Error;
        bool built = edits.Run(world, "Build", s => HighwayStage.Build(world, plan, roads, Library, RwgMixer.Empty, [], s, cancel: Cancel));

        Assert.Equal(advice is null, built);
        if (advice is null)
        {
            Assert.Null(error);
            Assert.Single(roads);
            return;
        }
        string reason = Assert.IsType<EditRefusedException>(error).Message;
        Assert.Contains("crosses a placed POI group", reason);
        Assert.EndsWith(advice, reason);
        Assert.False(undo.CanUndo);
        Assert.Empty(roads);
        Assert.Equal(before, world.Height.Data);
        Assert.True(world.Roads is null || world.Roads.Data.All(r => r == 0));
        // A plan made now goes round the group.
        if (!pinned)
            Assert.True(edits.Run(world, "Build", s => HighwayStage.Build(world, Plan(world), roads, Library, RwgMixer.Empty, [], s, cancel: Cancel)));
    }

    [Fact]
    public void Only_a_groups_outer_exits_are_dead_ends()
    {
        var world = TestWorlds.Flat(Size);
        Place(world, 1000, 1000, 0, Airport());

        Assert.Equal([(AirportGateway, 3), (Crossing, 0), (Crossing, 1), (Crossing, 3)],
            DeadEnds.Find(world, Library).Select(e => (e.Tile.Name, e.Dir)).OrderBy(e => e.Name == Crossing).ThenBy(e => e.Dir));
    }

    [Fact]
    public void An_earlier_plan_with_a_road_to_a_taxiway_builds_and_a_new_plan_drops_the_pinned_road()
    {
        var world = TestWorlds.Flat(Size);
        Place(world, 1000, 1000, 0, Airport());
        Loose(world, Gateway, 1000, 200);
        // The taxiway's south end, where earlier versions planned a road.
        RoadPlanPoint[] points = [new(1075, 349), new(1075, 500), new(810, 700), new(810, 850)];
        var taxiway = Assert.Single(world.Prefabs, p => p.Name == Taxiway);
        Assert.Equal((735, 850), (world.WorldToGrid(taxiway.Position.X), world.WorldToGrid(taxiway.Position.Z)));
        var old = new RoadPlan(1, false, [new(HighwayKind.Highway, [.. points], [.. points], true, true, Pinned: true)], [], []);

        var roads = new List<HighwayRoad>();
        string? error = null;
        var edits = new EditRunner(new UndoStack());
        edits.Failed += (_, e) => error = e.Error.ToString();
        edits.Run(world, "Build", s => HighwayStage.Build(world, old, roads, Library, RwgMixer.Empty, [], s, cancel: Cancel));
        Assert.Null(error);
        Assert.Single(roads);
        Assert.Empty(HighwayStage.OpenRoadEnds(world, old));

        var next = Plan(world, old);
        Assert.Contains(next.Notes, n => n.StartsWith("Dropped pinned roads"));
        Assert.DoesNotContain(next.Roads, r => r.Pinned);
    }
}
