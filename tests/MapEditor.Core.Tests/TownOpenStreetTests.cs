using System.Numerics;
using System.Text.Json;
using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

/// <summary>A town that the Town sites stage plans (#1056) or the Town tool draws (#1063) always has a street that a road can join.</summary>
public sealed class TownOpenStreetTests
{
    private const int North = 0, East = 1, South = 2, West = 3;

    // A hamlet has no gateway, like RWG's Old West towns. A village has one.
    private static readonly RwgMixer Mixer = RwgMixer.Parse(XDocument.Parse("""
        <rwgmixer>
          <world>
            <property name="world_size" value="0,99999"/>
            <property class="hamlet"><property name="tiles" value="1,4"/><property name="count" value="1, 3, 5"/></property>
            <property class="village"><property name="tiles" value="1,4"/><property name="count" value="1, 3, 5"/></property>
          </world>
          <township name="hamlet"><property name="spawn_gateway" value="false"/></township>
          <township name="village"/>
          <district name="downtown"><property name="spawn_weight" value="1"/><property name="required_township" value="hamlet,village"/></district>
          <district name="gateway"><property name="spawn_weight" value="0"/></district>
        </rwgmixer>
        """), 4096);

    private static readonly PrefabLibrary Library = LibraryWithout();

    private static PrefabLibrary LibraryWithout(params string[] tiles) => PrefabLibrary.Of(
        from district in new[] { "downtown_", "gateway_", "" }
        from shape in TownGenerator.ShapeNames
        let name = $"rwg_tile_{district}{shape}"
        where !tiles.Contains(name)
        select new PrefabInfo(name, "RWGTiles", new Int3(150, 22, 150), -12, 0, 0, ["streettile"], null));

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static World Desert(int size = 3000)
    {
        var world = new World { Name = "T", Size = size, Height = new Grid<ushort>(size, size), Water = new Grid<byte>(size, size) };
        Array.Fill(world.Height.Data, World.MetresToHeight(40));
        world.Biomes = new IndexedLayer(new Grid<byte>(size / 8, size / 8), [BiomeLayout.DesertColor]);
        return world;
    }

    private static void Flood(World world, GridRect area)
    {
        for (int z = area.Z0; z < area.Z1; z++)
            for (int x = area.X0; x < area.X1; x++) world.Water![x, z] = 50;
    }

    private static void FloodCell(World world, int cx, int cz) => Flood(world, new GridRect(cx, cz, cx + 1, cz + 1).Scale(TownSiteStage.Cell));

    private static TownSite Site(string township, params int[][] cells) => new() { Township = township, Seed = 3, Cells = [.. cells] };

    private static TownCells Cells(World world, PrefabLibrary? library = null) => TownCells.Build(world, BiomeTable.Vanilla, library ?? Library, null);

    private static List<PlannedTown> PlanTowns(World world, PrefabLibrary library, params TownSite[] sites) =>
        TownSiteStage.PlanTowns(world, library, Mixer, BiomeTable.Vanilla, Cells(world, library), sites, Cancel);

    /// <summary>The sides where a street leaves the town.</summary>
    private static List<(int Cx, int Cz, int Dir)> Open(PlannedTown town) => Open(town.Plan);

    private static List<(int Cx, int Cz, int Dir)> Open(TownPlan plan)
    {
        var cells = plan.Tiles.Select(t => (t.Cx, t.Cz)).ToHashSet();
        return [.. from t in plan.Tiles
                   from dir in Enumerable.Range(0, 4)
                   let ahead = HighwayStage.Outward(dir)
                   where (t.Exits & (1 << dir)) != 0 && !cells.Contains((t.Cx + (int)ahead.X, t.Cz + (int)ahead.Y))
                   select (t.Cx, t.Cz, dir)];
    }

    private static (int, int, int) OpenSide(World world, params TownSite[] sites) => Assert.Single(Open(PlanTowns(world, Library, sites)[0]));

    [Fact]
    public void Towns_without_a_gateway_open_the_sides_that_face_each_other()
    {
        var towns = PlanTowns(Desert(), Library, Site("hamlet", [6, 8], [7, 8]), Site("hamlet", [12, 8], [13, 8]));
        // The first town looks at a site that is planned after it.
        Assert.Equal((7, 8, East), Assert.Single(Open(towns[0])));
        Assert.Equal((12, 8, West), Assert.Single(Open(towns[1])));
        Assert.All(towns.SelectMany(t => t.Plan.Tiles), t => Assert.Equal(t.Exits, HighwayStage.StreetExits(Library.Find(t.Prefab!.Name)!, t.Prefab.Rotation)));
    }

    [Fact]
    public void A_town_faces_the_nearest_town_that_stands_in_the_world()
    {
        var world = Desert();
        AddTile(world, 7, 3);
        Assert.Equal((7, 8, South), OpenSide(world, Site("hamlet", [6, 8], [7, 8]), Site("hamlet", [16, 8])));
    }

    [Fact]
    public void A_town_of_one_tile_faces_the_nearest_town() =>
        Assert.Equal((7, 8, South), OpenSide(Desert(), Site("hamlet", [7, 8]), Site("hamlet", [7, 3])));

    [Fact]
    public void A_lone_town_faces_the_middle_of_the_world()
    {
        // The middle is the corner of cell (10, 10).
        Assert.Equal((4, 9, East), OpenSide(Desert(), Site("hamlet", [3, 9], [4, 9])));
        Assert.Equal((9, 15, South), OpenSide(Desert(), Site("hamlet", [9, 15], [9, 16])));
    }

    [Fact]
    public void A_box_drawn_by_hand_gets_an_open_street()
    {
        var box = Site("hamlet", [6, 8], [7, 8], [6, 9], [7, 9]);
        box.Exact = true;
        var town = PlanTowns(Desert(), Library, box, Site("hamlet", [7, 2]))[0];
        Assert.Equal((7, 8, South), Assert.Single(Open(town)));
        Assert.Equal(4, town.Plan.Tiles.Count);
    }

    [Fact]
    public void A_side_at_the_water_stays_closed()
    {
        var world = Desert();
        FloodCell(world, 8, 8);
        FloodCell(world, 7, 9);
        Assert.Equal((7, 8, South), OpenSide(world, Site("hamlet", [6, 8], [7, 8]), Site("hamlet", [13, 8])));
    }

    [Fact]
    public void A_pond_beside_the_way_out_does_not_close_the_side()
    {
        // No town fits on that cell, but a road does.
        var world = Desert();
        Flood(world, new GridRect(8 * 150 + 5, 8 * 150 + 5, 8 * 150 + 25, 8 * 150 + 25));
        Assert.False(Cells(world).IsValid(8, 8));
        Assert.Equal((7, 8, East), OpenSide(world, Site("hamlet", [6, 8], [7, 8]), Site("hamlet", [13, 8])));
    }

    [Fact]
    public void A_side_with_a_prefab_a_steep_slope_a_tunnel_a_POI_group_or_a_Keep_area_ahead_stays_closed()
    {
        TownSite[] sites = [Site("hamlet", [6, 8], [7, 8]), Site("hamlet", [13, 8])];
        var ahead = new GridRect(8, 8, 9, 9).Scale(TownSiteStage.Cell);

        var prefab = Desert();
        AddTile(prefab, 8, 8, "part_shed");
        Assert.NotEqual(East, OpenSide(prefab, sites).Item3);

        var steep = Desert();
        for (int z = ahead.Z0; z < ahead.Z1; z++)
            for (int x = ahead.X0 + 30; x < ahead.X1; x++) steep.Height[x, z] = World.MetresToHeight(90);
        Assert.NotEqual(East, OpenSide(steep, sites).Item3);

        // Through cell (8, 8), from west to east.
        List<PlacedTunnel> tunnels = [new() { Line = [new(1230, 1275, 40), new(1330, 1275, 40)], Width = 6, InsideHeight = 6, Surface = RoadType.Gravel,
            Start = new(false, 1240, 1, 10), End = new(false, 1320, -1, 90) }];
        var world = Desert();
        Assert.Equal(East, With(Cells(world)).Item3);
        Assert.NotEqual(East, With(TownCells.Build(world, BiomeTable.Vanilla, Library, null, tunnels: tunnels)).Item3);
        Assert.NotEqual(East, With(Cells(world).KeepClear([([ahead], 0)])).Item3);
        // The gap round a POI group is for towns, and a road can cross it.
        Assert.Equal(East, With(Cells(world).KeepClear([([new GridRect(9, 9, 10, 10).Scale(TownSiteStage.Cell)], 1)])).Item3);

        var (keptWorld, settings, stages) = Stages(sites);
        settings.KeepAreas = [KeepArea.Box(new GridRect(1400, 1230, 1480, 1300))];
        Assert.NotEqual(East, Assert.Single(Open(stages.PlanTowns(Cells(keptWorld), sites, settings.Towns, Cancel)[0])).Dir);

        (int, int, int) With(TownCells cells) => Assert.Single(Open(
            TownSiteStage.PlanTowns(world, Library, Mixer, BiomeTable.Vanilla, cells, sites, Cancel)[0]));
    }

    [Fact]
    public void A_town_with_water_on_every_side_opens_the_nearest_one()
    {
        var world = Desert();
        for (int cz = 7; cz <= 9; cz++)
            for (int cx = 5; cx <= 8; cx++)
                if (cz != 8 || cx is 5 or 8) FloodCell(world, cx, cz);
        Assert.Equal((7, 8, East), OpenSide(world, Site("hamlet", [6, 8], [7, 8]), Site("hamlet", [13, 8])));
    }

    [Fact]
    public void Another_side_opens_when_the_district_has_no_tile_of_the_new_shape()
    {
        TownSite[] sites = [Site("hamlet", [6, 8], [7, 8]), Site("hamlet", [13, 8])];
        // To the east the tile would be a straight one, and to the north or south a corner.
        var town = PlanTowns(Desert(), LibraryWithout("rwg_tile_downtown_straight"), sites)[0];
        Assert.NotEqual(East, Assert.Single(Open(town)).Dir);
        Assert.All(town.Plan.Tiles, t => Assert.StartsWith("rwg_tile_downtown_", t.Prefab!.Name));

        // Without either, a tile of no district is better than an empty cell.
        town = PlanTowns(Desert(), LibraryWithout("rwg_tile_downtown_straight", "rwg_tile_downtown_corner", "rwg_tile_straight"), sites)[0];
        Assert.NotEqual(East, Assert.Single(Open(town)).Dir);
        Assert.All(town.Plan.Tiles, t => Assert.NotNull(t.Prefab));
    }

    [Fact]
    public void An_organic_town_gets_one_open_street_only_when_it_has_none()
    {
        var organic = Site("hamlet", [6, 8], [7, 8]);
        organic.Land = [];
        TownSite[] sites = [organic, Site("hamlet", [13, 8])];
        Assert.Equal(4, Open(PlanTowns(Desert(), Library, sites)[0]).Count);

        // A pond in each cell round it leaves no cell for its outskirts.
        var world = Desert();
        for (int cz = 7; cz <= 9; cz++)
            for (int cx = 5; cx <= 8; cx++)
                if (cz != 8 || cx is 5 or 8) Flood(world, new GridRect(cx * 150 + 5, cz * 150 + 5, cx * 150 + 25, cz * 150 + 25));
        Assert.Equal((7, 8, East), Assert.Single(Open(PlanTowns(world, Library, sites)[0])));
    }

    [Fact]
    public void An_organic_town_with_a_tile_cut_off_from_the_rest_gives_that_tile_a_street()
    {
        // Ponds leave no usable cell beside the tile at (12, 13), so only the other tiles get streets out.
        var world = Desert();
        foreach (var (cx, cz) in new[] { (11, 13), (13, 13), (12, 12), (12, 14) })
            Flood(world, new GridRect(cx * 150 + 5, cz * 150 + 5, cx * 150 + 25, cz * 150 + 25));
        var organic = Site("hamlet", [6, 8], [7, 8], [12, 13]);
        organic.Land = [];
        Assert.All(Assert.Single(PlanTowns(world, Library, organic)).Plan.Tiles, t => Assert.NotEqual(0, t.Exits));
    }

    [Fact]
    public void A_town_with_a_gateway_keeps_the_exits_of_its_gateways()
    {
        var town = PlanTowns(Desert(), Library, Site("village", [6, 8], [7, 8]), Site("hamlet", [13, 8]))[0];
        var gateways = town.Plan.Tiles.Where(t => t.IsGateway).Select(t => (t.Cx, t.Cz)).ToHashSet();
        Assert.NotEmpty(gateways);
        Assert.All(Open(town), e => Assert.Contains((e.Cx, e.Cz), gateways));
        Assert.Equal(gateways.Count, Open(town).Count);
    }

    [Fact]
    public void Plan_roads_joins_the_towns_at_their_streets()
    {
        var (world, settings, stages) = Stages(Site("hamlet", [6, 8], [7, 8]), Site("hamlet", [13, 9]));
        var runner = new EditRunner(new UndoStack());
        Assert.True(runner.Run(world, "Build towns", s => stages.Towns(s, cancel: Cancel)));
        Assert.True(runner.Run(world, "Plan roads", s => stages.PlanRoads(s, cancel: Cancel)));

        var tiles = HighwayStage.ReadStreetTiles(world, Library).Values.Select(t => t.Tile).ToList();
        var road = Assert.Single(settings.RoadPlan!.Roads);
        Assert.True(road.StartsAtTown && road.EndsAtTown);
        foreach (var end in new[] { road.Line[0], road.Line[^1] })
            Assert.Contains(tiles, t => Enumerable.Range(0, 4).Any(dir =>
                (t.Exits & (1 << dir)) != 0 && Vector2.Distance(t.ExitPoint(dir), end.ToVector()) < 5));
    }

    [Fact]
    public void A_preview_changes_no_saved_site_and_opens_the_side_that_Build_opens()
    {
        var (world, settings, stages) = Stages(Site("village", [6, 8], [7, 8]), Site("hamlet", [13, 8]), Site("hamlet", [13, 13], [13, 14]));
        settings.Sites[0].Reserve = [[5, 8]];
        string Saved() => JsonSerializer.Serialize(settings.Sites);
        string before = Saved();

        var preview = stages.PlanTowns(Cells(world), settings.Sites, settings.Towns, Cancel);
        Assert.Equal(before, Saved());
        Assert.Contains(preview[0].Plan.Tiles, t => t.IsGateway && (t.Cx, t.Cz) != (5, 8));

        var undo = new UndoStack();
        Assert.True(new EditRunner(undo).Run(world, "Build towns", s => stages.Towns(s, cancel: Cancel)));
        for (int i = 0; i < preview.Count; i++)
        {
            var site = settings.Sites[i];
            Assert.True(site.Built);
            Assert.Equal(preview[i].Plan.Tiles.Select(t => (t.Cx, t.Cz)).Order(), site.AllCells.Order());
            var built = HighwayStage.ReadStreetTiles(world, Library);
            Assert.All(preview[i].Plan.Tiles, t => Assert.Equal(t.Exits, built[(t.X0, t.Z0)].Tile.Exits));
        }

        undo.Undo();
        Assert.Equal(before, Saved());
        Assert.Empty(world.Prefabs);
    }

    // ---- towns drawn with the Town tool (#1063) ----

    /// <summary>Two cells side by side, (6, 8) and (7, 8) of the world's grid.</summary>
    private static readonly GridRect Pair = new GridRect(6, 8, 8, 9).Scale(TownSiteStage.Cell);

    private static TownPlan Draw(World world, GridRect box, Func<TownOptions, TownOptions>? change = null)
    {
        var options = new TownOptions(Mixer.BuildableTownships.Single(t => t.Name == "hamlet"), 3);
        return TownGenerator.Plan(world, Library, Mixer, BiomeTable.Vanilla, box, change?.Invoke(options) ?? options);
    }

    /// <summary>The one open side of a drawn town: its cell, counted from the box's corner, and the direction.</summary>
    private static (int Cx, int Cz, int Dir) DrawnSide(World world, GridRect box, Func<TownOptions, TownOptions>? change = null) =>
        Assert.Single(Open(Draw(world, box, change)));

    /// <summary>A world with a town to the east of <see cref="Pair"/>.</summary>
    private static World TownToTheEast()
    {
        var world = Desert();
        AddTile(world, 13, 8);
        return world;
    }

    private static void AddPrefab(World world, int x, int z, PlacedPoiGroup? group = null) => world.Prefabs.Add(new PrefabInstance
    {
        Name = "part_shed", Position = new Int3(world.GridToWorld(x), 40, world.GridToWorld(z)), Group = group,
    });

    private static void PaintRoad(World world, GridRect area)
    {
        world.Roads ??= new Grid<byte>(world.Size, world.Size);
        for (int z = area.Z0; z < area.Z1; z++)
            for (int x = area.X0; x < area.X1; x++) world.Roads[x, z] = (byte)RoadType.Gravel;
    }

    [Fact]
    public void A_drawn_town_without_a_road_opens_a_street_to_the_nearest_town()
    {
        var world = Desert();
        AddTile(world, 7, 3);
        AddTile(world, 18, 8);
        var plan = Draw(world, Pair);
        Assert.Equal((1, 0, South), Assert.Single(Open(plan)));
        Assert.All(plan.Tiles, t => Assert.Equal(t.Exits, HighwayStage.StreetExits(Library.Find(t.Prefab!.Name)!, t.Prefab.Rotation)));
        Assert.Contains("no road within 2 km of the town", plan.Warnings);

        Assert.Equal((0, 0, South), DrawnSide(world, new GridRect(7, 8, 8, 9).Scale(TownSiteStage.Cell)));
    }

    [Fact]
    public void A_drawn_lone_town_faces_the_middle_of_the_world()
    {
        Assert.Equal((1, 0, East), DrawnSide(Desert(), new GridRect(3, 9, 5, 10).Scale(TownSiteStage.Cell)));
        Assert.Equal((0, 0, South), DrawnSide(Desert(), new GridRect(9, 15, 10, 17).Scale(TownSiteStage.Cell)));
    }

    [Fact]
    public void A_drawn_town_opens_another_side_when_the_nearest_is_water()
    {
        var world = TownToTheEast();
        Assert.Equal((1, 0, East), DrawnSide(world, Pair));
        FloodCell(world, 8, 8);
        FloodCell(world, 7, 9);
        Assert.Equal((1, 0, South), DrawnSide(world, Pair));
    }

    [Fact]
    public void A_drawn_town_opens_another_side_when_something_that_stays_is_in_the_way()
    {
        // The way out to the east starts at (1200, 1275).
        var prefab = TownToTheEast();
        AddPrefab(prefab, 1235, 1270);
        Assert.NotEqual(East, DrawnSide(prefab, Pair).Dir);

        var beside = TownToTheEast();
        AddPrefab(beside, 1235, 1220);
        Assert.Equal(East, DrawnSide(beside, Pair).Dir);

        var group = TownToTheEast();
        AddPrefab(group, 1235, 1270, new PlacedPoiGroup(Guid.NewGuid(), "Group", 40, []));
        Assert.NotEqual(East, DrawnSide(group, Pair).Dir);

        // The ground where a piece of a group was removed belongs to the group too.
        var emptied = TownToTheEast();
        AddPrefab(emptied, 1235, 1400, new PlacedPoiGroup(Guid.NewGuid(), "Group", 40, []) { EmptiedAreas = [new GridRect(1230, 1270, 1240, 1280)] });
        Assert.NotEqual(East, DrawnSide(emptied, Pair).Dir);

        var steep = TownToTheEast();
        for (int z = 1200; z < 1350; z++)
            for (int x = 1230; x < 1350; x++) steep.Height[x, z] = World.MetresToHeight(90);
        Assert.NotEqual(East, DrawnSide(steep, Pair).Dir);

        var radiation = TownToTheEast();
        radiation.Radiation = new Grid<byte>(radiation.Size, radiation.Size);
        radiation.Radiation[1300, 1300] = 1;
        Assert.NotEqual(East, DrawnSide(radiation, Pair).Dir);

        List<PlacedTunnel> tunnels = [new() { Line = [new(1230, 1275, 40), new(1330, 1275, 40)], Width = 6, InsideHeight = 6, Surface = RoadType.Gravel,
            Start = new(false, 1240, 1, 10), End = new(false, 1320, -1, 90) }];
        Assert.NotEqual(East, DrawnSide(TownToTheEast(), Pair, o => o with { Tunnels = tunnels }).Dir);

        List<PlacedBridge> bridges = [new() { Line = 1266, Start = 1220, Pieces = 4 }];
        Assert.NotEqual(East, DrawnSide(TownToTheEast(), Pair, o => o with { Bridges = new BridgeOwners(bridges, null) }).Dir);
    }

    [Fact]
    public void A_prefab_that_a_drawn_town_replaces_does_not_close_a_side()
    {
        // The end of a street tile that reaches from the town's cell over the way out.
        var world = TownToTheEast();
        world.Prefabs.Add(new PrefabInstance { Name = "rwg_tile_cap", Position = new Int3(world.GridToWorld(1100), 40, world.GridToWorld(1200)) });
        var plan = Draw(world, Pair);
        Assert.Single(plan.Removed);
        Assert.Equal((1, 0, East), Assert.Single(Open(plan)));
    }

    [Fact]
    public void A_drawn_town_does_not_face_a_town_that_it_replaces()
    {
        var world = TownToTheEast();
        AddTile(world, 7, 8);
        Assert.Equal((1, 0, East), DrawnSide(world, Pair));
    }

    [Fact]
    public void A_drawn_town_off_the_grid_or_at_the_edge_of_the_world_opens_a_free_side()
    {
        var world = TownToTheEast();
        var box = new GridRect(975, 1240, 1275, 1390);
        Assert.Equal((1, 0, East), DrawnSide(world, box));
        AddPrefab(world, 1310, 1312);
        Assert.NotEqual(East, DrawnSide(world, box).Dir);

        // Between this town and the edge there is room for a road, but not for a tile.
        var edge = Desert();
        foreach (var water in new[] { new GridRect(225, 1200, 300, 1430), new GridRect(70, 1395, 220, 1460), new GridRect(70, 1170, 220, 1235) }) Flood(edge, water);
        Assert.Equal((0, 0, West), DrawnSide(edge, new GridRect(70, 1240, 220, 1390)));
    }

    [Fact]
    public void A_drawn_town_without_link_roads_has_an_open_street()
    {
        var world = TownToTheEast();
        PaintRoad(world, new GridRect(0, 1000, 3000, 1009));
        var plan = Draw(world, Pair, o => o with { ConnectRoads = false });
        Assert.Equal((1, 0, East), Assert.Single(Open(plan)));
        Assert.Empty(plan.Roads);
        Assert.DoesNotContain(plan.Warnings, w => w.Contains("road"));
    }

    [Fact]
    public void A_drawn_town_with_a_road_near_opens_the_side_nearest_the_road()
    {
        var world = TownToTheEast();
        PaintRoad(world, new GridRect(0, 1000, 3000, 1009));
        var plan = Draw(world, Pair);
        Assert.Equal((0, 0, South), Assert.Single(Open(plan)));
        Assert.Single(plan.Roads);
        Assert.DoesNotContain(plan.Warnings, w => w.Contains("road"));
    }

    [Fact]
    public void A_road_just_too_far_from_every_side_keeps_its_own_warning()
    {
        // Within 2 km of the corner at (1200, 1350), but not of the middle of a side.
        var world = TownToTheEast();
        PaintRoad(world, new GridRect(2606, 2756, 2610, 2760));
        var plan = Draw(world, Pair);
        Assert.Single(Open(plan));
        Assert.Contains("no town exit faces a road within 2 km", plan.Warnings);
        Assert.DoesNotContain("no road within 2 km of the town", plan.Warnings);
    }

    [Fact]
    public void A_drawn_organic_town_with_one_dry_side_opens_it()
    {
        // Its core is cells (8, 8) to (9, 9). Water lies on every side but one.
        var world = Desert();
        AddTile(world, 3, 8);
        foreach (var (cx, cz) in new[] { (8, 10), (9, 10), (10, 8), (8, 7), (9, 7), (7, 8), (7, 9) }) FloodCell(world, cx, cz);
        var plan = Draw(world, new GridRect(6, 6, 12, 12).Scale(TownSiteStage.Cell), o => o with { Organic = true });
        Assert.Equal(4, plan.Tiles.Count);
        Assert.Equal((3, 3, East), Assert.Single(Open(plan)));
    }

    [Fact]
    public void Plan_roads_joins_a_drawn_town_at_its_street()
    {
        var (world, settings, stages) = Stages();
        AddTile(world, 13, 9);
        var plan = Draw(world, Pair);
        var (tile, dir) = (plan.Tiles.Single(t => t.Cx == 1), East);
        var runner = new EditRunner(new UndoStack());
        Assert.True(runner.Run(world, "Build town", s => TownGenerator.Apply(world, Library, plan, s)));
        Assert.True(runner.Run(world, "Plan roads", s => stages.PlanRoads(s, cancel: Cancel)));

        var built = HighwayStage.ReadStreetTiles(world, Library)[(tile.X0, tile.Z0)].Tile;
        Assert.NotEqual(0, built.Exits & (1 << dir));
        var road = Assert.Single(settings.RoadPlan!.Roads);
        Assert.Contains(new[] { road.Line[0], road.Line[^1] }, end => Vector2.Distance(tile.ExitPoint(dir), end.ToVector()) < 5);
    }

    private static (World, GeneratorSettings, GeneratorStages) Stages(params TownSite[] sites)
    {
        var world = Desert();
        world.Roads = new Grid<byte>(world.Size, world.Size);
        var settings = new GeneratorSettings { Sites = [.. sites] };
        return (world, settings, new GeneratorStages(world, settings, new GeneratorData(StampLibrary.Empty, Mixer, Library, BiomeTable.Vanilla)));
    }

    private static void AddTile(World world, int cx, int cz, string name = "rwg_tile_downtown_cap") => world.Prefabs.Add(new PrefabInstance
    {
        Name = name,
        Position = new Int3(world.GridToWorld(cx * TownSiteStage.Cell), 40, world.GridToWorld(cz * TownSiteStage.Cell)),
    });
}
