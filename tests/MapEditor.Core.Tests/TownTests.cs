using System.Numerics;
using System.Text.Json;
using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class TownTests
{
    private static readonly RwgMixer Mixer = RwgMixer.Parse(XDocument.Parse("""
        <rwgmixer>
          <world>
            <property name="world_size" value="0,99999"/>
            <property class="town"><property name="tiles" value="9,40"/></property>
            <property class="roadside"><property name="tiles" value="1,1"/></property>
          </world>
          <township name="wilderness"/>
          <township name="town">
            <property name="biomes" value="desert"/>
            <property name="outskirt_district" value="rural, .5"/>
          </township>
          <township name="roadside"><property name="spawn_trader" value="false"/></township>
          <district name="downtown">
            <property name="spawn_weight" value="1"/>
            <property name="required_township" value="town"/>
            <property name="avoided_neighbor_districts" value="rural"/>
          </district>
          <district name="residential">
            <property name="spawn_weight" value="1"/>
            <property name="required_township" value="town"/>
          </district>
          <district name="rural">
            <property name="spawn_weight" value="0"/>
            <property name="required_township" value="town"/>
            <property name="spawn_custom_size_prefabs" value="true"/>
          </district>
          <district name="gateway"><property name="spawn_weight" value="0"/></district>
        </rwgmixer>
        """), 2048);

    private static readonly BiomeTable Biomes = BiomeTable.Vanilla;

    private static TownshipType Town => Mixer.Townships.First(t => t.Name == "town");

    /// <summary>Street tiles of every shape for each district (no gateway caps, as in the game), and a POI per district.</summary>
    private static readonly PrefabLibrary Library = PrefabLibrary.Of(MakeLibrary());

    private static IEnumerable<PrefabInfo> MakeLibrary(string tileFolder = "RWGTiles")
    {
        foreach (var district in new[] { "downtown", "residential", "rural", "gateway" })
            foreach (var shape in TownGenerator.ShapeNames)
            {
                if (district == "gateway" && shape == "cap") continue;
                yield return new PrefabInfo($"rwg_tile_{district}_{shape}", tileFolder, new Int3(150, 22, 150), -12, 0, 0, ["streettile"], null)
                {
                    Markers =
                    [
                        new PrefabMarker(new Int3(10, 12, 10), new Int3(25, 0, 25), MarkerType.POISpawn, "1"),
                        new PrefabMarker(new Int3(90, 12, 90), new Int3(25, 0, 25), MarkerType.POISpawn, "2"),
                        new PrefabMarker(new Int3(70, 12, 70), new Int3(1, 1, 1), MarkerType.PartSpawn, "light", Part: "part_light"),
                    ],
                };
            }
        yield return new PrefabInfo("shop_01", "POIs", new Int3(24, 20, 25), -1, 0, 2, ["downtown"], null);
        yield return new PrefabInfo("house_01", "POIs", new Int3(20, 15, 22), -1, 0, 1, ["residential"], null);
        yield return new PrefabInfo("house_02", "POIs", new Int3(25, 15, 25), -1, 0, 1, ["residential"], null);
        yield return new PrefabInfo("farm_01", "POIs", new Int3(18, 10, 20), -1, 0, 1, ["rural"], null);
        yield return new PrefabInfo("part_light", "Parts", new Int3(1, 5, 1), 0, 0, 0, ["part"], null);
    }

    private static TownTile? At(TownPlan plan, int cx, int cz) => plan.Tiles.FirstOrDefault(t => t.Cx == cx && t.Cz == cz);

    /// <summary>The tile covering grid point (x, z).</summary>
    private static TownTile? Covering(TownPlan plan, int x, int z) =>
        plan.Tiles.FirstOrDefault(t => x >= t.X0 && x < t.X0 + 150 && z >= t.Z0 && z < t.Z0 + 150);

    private static readonly (int X, int Z)[] Dirs = [(0, 1), (1, 0), (0, -1), (-1, 0)];

    [Fact]
    public void Flattening_eases_into_the_blend_beside_an_existing_street_tile()
    {
        var world = TestWorlds.Flat(1500);
        var tile = new TownTile(3, 3);
        world.Prefabs.Add(StreetTileAt(world, tile, 40));
        var edits = new EditRunner(new UndoStack());

        Assert.True(edits.Run(world, "Flatten", s =>
            PrefabPlacer.Flatten(world, new GridRect(410, 500, 430, 520), 64, 50, s, library: Library)));

        AssertTileGround(world, tile, 40);
        ushort near = world.Height[449, 510], farther = world.Height[444, 510];
        Assert.True(World.MetresToHeight(40) < near && near < farther && farther < World.MetresToHeight(64));
    }

    [Fact]
    public void A_town_blend_leaves_the_tiles_of_a_touching_town_at_their_own_level()
    {
        var world = TestWorlds.Flat(1500);
        var first = new TownPlan { Township = Town, Ground = 45 };
        first.Tiles.Add(new TownTile(3, 3));
        first.Prefabs.Add(StreetTileAt(world, first.Tiles[0], first.Ground));
        var next = new TownPlan { Township = Town, Ground = 69 };
        next.Tiles.AddRange([new(2, 3), new(2, 4), new(3, 4)]);
        next.Prefabs.AddRange(next.Tiles.Select(t => StreetTileAt(world, t, next.Ground)));
        var edits = new EditRunner(new UndoStack());

        Assert.True(edits.Run(world, "First town", s => TownGenerator.Apply(world, Library, first, s)));
        Assert.True(edits.Run(world, "Next town", s => TownGenerator.Apply(world, Library, next, s)));

        AssertTileGround(world, first.Tiles[0], first.Ground);
        Assert.All(next.Tiles, t => AssertTileGround(world, t, next.Ground));
    }

    [Fact]
    public void Placing_a_poi_beside_a_street_tile_leaves_the_tile_at_its_own_level()
    {
        var world = TestWorlds.Flat(1500);
        var tile = new TownTile(3, 3);
        world.Prefabs.Add(StreetTileAt(world, tile, 40));
        var house = Library.Find("house_01")!;
        var spot = new PrefabSpot(world.GridToWorld(430), PrefabPlacer.PrefabY(house, 55), world.GridToWorld(500), 0);
        var edits = new EditRunner(new UndoStack());

        Assert.True(edits.Run(world, "Place POI", s => PrefabPlacer.Place(world, house, spot, true, s, library: Library)));

        Assert.Equal(World.MetresToHeight(55), world.Height[449, 510]);
        AssertTileGround(world, tile, 40);
    }

    [Fact]
    public void An_organic_town_opens_streets_out_all_round_its_core()
    {
        var world = TestWorlds.Flat(2048);
        List<(int, int)> core = [.. from z in new[] { 5, 6, 7 } from x in new[] { 5, 6, 7 } select (x, z)];
        var room = (from z in Enumerable.Range(4, 5) from x in Enumerable.Range(4, 5) select (x, z)).ToHashSet();
        List<(int X, int Z, int Dir)> Out(bool organic)
        {
            var plan = TownGenerator.PlanCells(world, Library, Mixer, Biomes, core, room, new TownOptions(Town, 5) { NoOutskirts = true, Organic = organic });
            return [.. from t in plan.Tiles where !t.IsGateway from dir in Enumerable.Range(0, 4)
                where (t.Exits & 1 << dir) != 0 && At(plan, t.Cx + Dirs[dir].X, t.Cz + Dirs[dir].Z) is null select (t.Cx, t.Cz, dir)];
        }

        Assert.Empty(Out(false));
        var open = Out(true);
        Assert.InRange(open.Count, 5, 9);
        // On every side of the town.
        Assert.Equal(4, open.Select(e => e.Dir).Distinct().Count());

        // But not towards land the town can't use.
        room.RemoveWhere(c => c.x == 8);
        Assert.DoesNotContain(Out(true), e => e.Dir == 1);
    }

    private static PrefabInstance StreetTileAt(World world, TownTile tile, int ground)
    {
        var info = Library.Find("rwg_tile_downtown_cap")!;
        return new PrefabInstance
        {
            Name = info.Name,
            Position = new Int3(world.GridToWorld(tile.X0), PrefabPlacer.PrefabY(info, ground), world.GridToWorld(tile.Z0)),
        };
    }

    private static void AssertTileGround(World world, TownTile tile, int ground)
    {
        ushort raw = World.MetresToHeight(ground);
        var cells = tile.Cells;
        for (int z = cells.Z0; z < cells.Z1; z++)
            Assert.True(world.Height.Row(z)[cells.X0..cells.X1].IndexOfAnyExcept(raw) < 0, $"Tile ground changed on row {z}");
    }

    [Fact]
    public void Road_shapes_turn_clockwise_and_cover_every_exit_set()
    {
        Assert.Equal((0, 0), TownGenerator.ShapeFor(0b0101)); // straight north-south
        Assert.Equal((0, 1), TownGenerator.ShapeFor(0b1010)); // straight east-west
        Assert.Equal((2, 0), TownGenerator.ShapeFor(0b1111));
        Assert.Equal((3, 0), TownGenerator.ShapeFor(0b0100)); // the cap's street leaves south
        Assert.Equal((3, 2), TownGenerator.ShapeFor(0b0001));
        for (int exits = 1; exits < 16; exits++) Assert.NotEqual(-1, TownGenerator.ShapeFor(exits).Shape);
        Assert.Equal(-1, TownGenerator.ShapeFor(0).Shape);
    }

    [Fact]
    public void Tile_rotation_swaps_one_and_three_like_spawnStreetTile()
    {
        var tile = Library.Find("rwg_tile_residential_cap")!;
        Assert.Equal(0, TownGenerator.TileRotation(tile, 0));
        Assert.Equal(3, TownGenerator.TileRotation(tile, 1));
        Assert.Equal(2, TownGenerator.TileRotation(tile, 2));
        Assert.Equal(1, TownGenerator.TileRotation(tile, 3));
    }

    [Fact]
    public void Districts_take_their_share_from_the_centre_out()
    {
        var tiles = new List<TownTile>();
        for (int z = 0; z < 3; z++)
            for (int x = 0; x < 3; x++)
                tiles.Add(new TownTile(10 + x, 10 + z));
        var districts = new[] { Mixer.Districts["residential"], Mixer.Districts["downtown"] };

        var left = TownGenerator.AssignDistricts(tiles, districts, TownGenerator.CentreTile(tiles));

        Assert.Empty(left);
        // Downtown goes first and takes round(9 / 2) = 4 (to even), starting at the centre; residential takes the rest.
        Assert.Equal("downtown", tiles.Single(t => (t.Cx, t.Cz) == (11, 11)).District!.Name);
        Assert.Equal(4, tiles.Count(t => t.District!.Name == "downtown"));
        Assert.Equal(5, tiles.Count(t => t.District!.Name == "residential"));
    }

    [Fact]
    public void Downtown_keeps_away_from_rural_outskirts()
    {
        // A row of four with rural at the west end: downtown may not start next to it.
        var rural = new TownTile(0, 0) { District = Mixer.Districts["rural"] };
        var tiles = new List<TownTile> { rural, new(1, 0), new(2, 0), new(3, 0) };
        TownGenerator.AssignDistricts(tiles, [Mixer.Districts["downtown"], Mixer.Districts["residential"]], tiles[1]);
        Assert.NotEqual("downtown", tiles[1].District?.Name);
    }

    [Fact]
    public void A_planned_town_has_a_tile_on_every_cell_with_matching_streets()
    {
        var world = TestWorlds.Flat(1500);
        var plan = TownGenerator.Plan(world, Library, Mixer, Biomes, new GridRect(150, 150, 1200, 1200), new TownOptions(Town, 7));

        Assert.NotEmpty(plan.Tiles);
        Assert.All(plan.Tiles, t => Assert.NotNull(t.Prefab));
        Assert.All(plan.Tiles, t => Assert.NotEqual(0, t.Exits));
        Assert.Contains(plan.Tiles, t => t.District!.Name == "downtown");
        Assert.Contains(plan.Tiles, t => t.District!.Name == "rural");
        Assert.Contains(plan.Tiles, t => t.IsGateway);

        foreach (var t in plan.Tiles)
            for (int dir = 0; dir < 4; dir++)
            {
                // A street into a neighbour is met by one coming back.
                if (At(plan, t.Cx + Dirs[dir].X, t.Cz + Dirs[dir].Z) is not { } n) continue;
                Assert.Equal((t.Exits >> dir) & 1, (n.Exits >> ((dir + 2) & 3)) & 1);
            }

        foreach (var g in plan.Tiles.Where(t => t.IsGateway))
        {
            Assert.Equal(1, Dirs.Count(d => At(plan, g.Cx + d.X, g.Cz + d.Z) is not null));
            Assert.StartsWith("rwg_tile_gateway_straight", g.Prefab!.Name); // into town and out the far side
        }

        // Every tile's prefab matches its streets.
        foreach (var t in plan.Tiles)
            Assert.StartsWith($"rwg_tile_{t.District!.PrefabName}{TownGenerator.ShapeNames[TownGenerator.ShapeFor(t.Exits).Shape]}", t.Prefab!.Name);

        // Ground: ceil(40) + 3, tiles at ground + 1 + YOffset.
        Assert.Equal(43, plan.Ground);
        Assert.All(plan.Tiles, t => Assert.Equal(43 + 1 - 12, t.Prefab!.Position.Y));
        Assert.True(plan.PoiCount > 0);
        Assert.True(plan.PartCount > 0);
    }

    [Fact]
    public void POIs_go_into_lots_of_their_district()
    {
        var world = TestWorlds.Flat(1500);
        var plan = TownGenerator.Plan(world, Library, Mixer, Biomes, new GridRect(150, 150, 1200, 1200), new TownOptions(Town, 3));
        foreach (var poi in plan.Prefabs.Where(p => !p.Name.StartsWith("rwg_tile_") && p.Name != "part_light"))
        {
            int gx = world.WorldToGrid(poi.Position.X), gz = world.WorldToGrid(poi.Position.Z);
            var tile = Covering(plan, gx, gz)!;
            Assert.Contains(tile.District!.Name, Library.Find(poi.Name)!.Tags);
            // On the tile's level: tile y + marker y + the POI's YOffset.
            Assert.Equal(tile.Prefab!.Position.Y + 12 - 1, poi.Position.Y);
        }
    }

    [Fact]
    public void The_same_seed_gives_the_same_town()
    {
        var world = TestWorlds.Flat(1500);
        var sel = new GridRect(150, 150, 1200, 1200);
        string Key(TownPlan p) => string.Join(";", p.Prefabs.Select(i => $"{i.Name}@{i.Position}/{i.Rotation}"));
        var a = TownGenerator.Plan(world, Library, Mixer, Biomes, sel, new TownOptions(Town, 11));
        var b = TownGenerator.Plan(world, Library, Mixer, Biomes, sel, new TownOptions(Town, 11));
        Assert.Equal(Key(a), Key(b));
    }

    [Fact]
    public void Applying_flattens_the_town_and_undo_puts_everything_back()
    {
        var world = TestWorlds.Flat(1500);
        // A hill in the middle of the town.
        for (int z = 600; z < 700; z++)
            for (int x = 600; x < 700; x++)
                world.Height[x, z] = World.MetresToHeight(55);
        var before = (ushort[])world.Height.Data.Clone();
        var plan = TownGenerator.Plan(world, Library, Mixer, Biomes, new GridRect(150, 150, 1200, 1200), new TownOptions(Town, 5));

        var session = new EditSession("Build town");
        TownGenerator.Apply(world, Library, plan, session);
        foreach (var t in plan.Tiles)
            Assert.Equal(plan.Ground, World.HeightToMetres(world.Height[t.X0 + 75, t.Z0 + 75]), 0.01);
        Assert.Equal(plan.Prefabs.Count, world.Prefabs.Count);

        var undo = new UndoStack();
        undo.Push(session);
        undo.Undo();
        Assert.Equal(before, world.Height.Data);
        Assert.Empty(world.Prefabs);
    }

    [Fact]
    public void Prefabs_in_the_way_are_replaced_or_left_alone()
    {
        var world = TestWorlds.Flat(1500);
        var house = new PrefabInstance { Name = "house_01", Position = new Int3(world.GridToWorld(620), 41, world.GridToWorld(620)) };
        world.Prefabs.Add(house);
        var sel = new GridRect(150, 150, 1200, 1200);

        var replace = TownGenerator.Plan(world, Library, Mixer, Biomes, sel, new TownOptions(Town, 1));
        Assert.Contains(house, replace.Removed);

        var keep = TownGenerator.Plan(world, Library, Mixer, Biomes, sel, new TownOptions(Town, 1) { ReplacePrefabs = false });
        Assert.Empty(keep.Removed);
        Assert.Null(Covering(keep, 620, 620));
    }

    // ---- what blocks the Town tool (#1036) ----

    private const string TownInTheWay = "another town is in the way", RoadInTheWay = "an asphalt road is in the way",
        BothInTheWay = "another town and an asphalt road are in the way";

    private static string? InTheWay(World world, GridRect selection) => TownObstacles.Find(world, Library, new GeneratorSettings(), selection);

    private static void Paint(World world, GridRect area, RoadType type)
    {
        world.Roads ??= new Grid<byte>(world.Size, world.Size);
        for (int z = area.Z0; z < area.Z1; z++) world.Roads.Row(z)[area.X0..area.X1].Fill((byte)type);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_street_tile_in_the_selection_blocks_a_town(bool grouped)
    {
        var world = TestWorlds.Flat(1500);
        var tile = StreetTileAt(world, new TownTile(4, 4), 40);
        if (grouped) tile.Group = new PlacedPoiGroup(Guid.NewGuid(), "Group", 40, []);
        world.Prefabs.Add(tile);

        Assert.Equal(TownInTheWay, InTheWay(world, new GridRect(150, 150, 1200, 1200)));
        Assert.Equal(TownInTheWay, InTheWay(world, new GridRect(451, 600, 601, 750)));
        // Edges that touch don't overlap.
        foreach (var beside in new GridRect[] { new(450, 600, 600, 750), new(750, 600, 900, 750), new(600, 450, 750, 600), new(600, 750, 750, 900) })
            Assert.Null(InTheWay(world, beside));
    }

    [Fact]
    public void A_street_tile_without_its_file_blocks_a_town_too()
    {
        var world = TestWorlds.Flat(1500);
        world.Prefabs.Add(new PrefabInstance { Name = "rwg_tile_mod_cap", Position = new Int3(world.GridToWorld(600), 28, world.GridToWorld(600)) });

        Assert.Equal(TownInTheWay, InTheWay(world, new GridRect(700, 700, 850, 850)));
    }

    [Fact]
    public void Only_asphalt_in_the_selection_blocks_a_town()
    {
        var world = TestWorlds.Flat(1500);
        var selection = new GridRect(150, 150, 1200, 1200);
        Assert.Null(InTheWay(world, selection));

        Paint(world, new(0, 100, 1500, 150), RoadType.Asphalt);
        Paint(world, new(1200, 0, 1210, 1500), RoadType.Asphalt);
        Paint(world, new(150, 400, 1200, 409), RoadType.Gravel);
        Paint(world, new(150, 500, 1200, 509), RoadType.Water);
        Assert.Null(InTheWay(world, selection));

        world.Roads![1199, 1199] = (byte)RoadType.Asphalt;
        Assert.Equal(RoadInTheWay, InTheWay(world, selection));
        // A selection past the edge of the world counts for the part inside.
        Assert.Equal(RoadInTheWay, InTheWay(world, new GridRect(1050, 1050, 1800, 1800)));
    }

    [Fact]
    public void The_streets_of_a_town_in_the_way_are_not_reported_as_a_road()
    {
        var world = TestWorlds.Flat(1500);
        world.Prefabs.Add(StreetTileAt(world, new TownTile(4, 4), 40));
        Paint(world, new(600, 670, 750, 680), RoadType.Asphalt);
        var selection = new GridRect(150, 150, 1200, 1200);
        Assert.Equal(TownInTheWay, InTheWay(world, selection));

        Paint(world, new(750, 670, 760, 680), RoadType.Asphalt);
        Assert.Equal(BothInTheWay, InTheWay(world, selection));
    }

    [Fact]
    public void A_single_POI_does_not_block_a_town_and_is_replaced()
    {
        var world = TestWorlds.Flat(1500);
        var house = new PrefabInstance { Name = "house_01", Position = new Int3(world.GridToWorld(620), 41, world.GridToWorld(620)) };
        world.Prefabs.Add(house);
        var selection = new GridRect(150, 150, 1200, 1200);

        Assert.Null(InTheWay(world, selection));
        Assert.Contains(house, TownGenerator.Plan(world, Library, Mixer, Biomes, selection, new TownOptions(Town, 1)).Removed);
    }

    [Fact]
    public void A_town_beside_a_highway_is_not_blocked_and_gets_a_link_road_to_it()
    {
        var world = TestWorlds.Flat(1500);
        Paint(world, new(0, 48, 1500, 52), RoadType.Asphalt);
        var selection = new GridRect(150, 150, 1200, 1200);

        Assert.Null(InTheWay(world, selection));
        Assert.Contains(TownGenerator.Plan(world, Library, Mixer, Biomes, selection, new TownOptions(Town, 2)).Roads, r => r.Points[^1].Y < 52);
    }

    private static readonly PrefabLibrary BridgeLibrary = PrefabLibrary.Of(MakeLibrary().Concat(
    [
        new PrefabInfo(BridgeOp.Tile, "POIs", new Int3(14, 14, 9), -1, 0, 0, ["rwgonly"], null),
        new PrefabInfo(BridgeOp.End, "POIs", new Int3(14, 14, 9), -1, 0, 0, ["rwgonly"], null),
    ]));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Town_replacement_leaves_the_whole_bridge_ready_for_teardown(bool stage)
    {
        var world = TestWorlds.Flat(1024, roads: true);
        var line = new BridgeLine(false, 460, 456, 20);
        var kit = BridgeKit.From(BridgeLibrary)!;
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        var bridges = new List<PlacedBridge>();
        var roads = new List<HighwayRoad>();
        var house = new PrefabInstance { Name = "house_01", Position = new Int3(world.GridToWorld(620), 41, world.GridToWorld(620)) };
        Assert.True(edits.Run(world, "Build bridge", s =>
        {
            if (stage)
            {
                s.TouchList(roads, r => r.Clone(), line.Rect);
                roads.Add(BridgeOp.Build(world, new BridgePlan(kit, line.AlongZ, line.Line, line.Start, line.Pieces, 44), s));
            }
            else BridgeTool.Add(world, kit, bridges, line, 44, s, wrecks: false);
            s.TouchList(world.Prefabs, p => p.Clone(), new GridRect(620, 620, 640, 642));
            world.Prefabs.Add(house);
        }));
        var pieces = stage ? roads.Single().Prefabs : bridges.Single().Prefabs;
        string BridgeRecords() => JsonSerializer.Serialize(bridges) + JsonSerializer.Serialize(roads);
        var records = BridgeRecords();
        var height = (ushort[])world.Height.Data.Clone();
        var paint = (byte[])world.Roads!.Data.Clone();
        var before = world.Prefabs.Select(PlacedPrefab.Of).ToList();
        var areas = new List<GridRect> { line.Rect };
        if (!stage)
        {
            var bridge = bridges.Single();
            Assert.True(bridge.StartRampLength > 0);
            Assert.True(bridge.EndRampLength > 0);
            areas.Add(new GridRect(line.Start - (int)bridge.StartRampLength!.Value, line.Rect.Z0, line.Start, line.Rect.Z1));
            areas.Add(new GridRect(line.End, line.Rect.Z0, line.End + (int)bridge.EndRampLength!.Value, line.Rect.Z1));
        }
        var selection = new GridRect(300, 300, 900, 900);
        TownPlan Plan()
        {
            var result = TownGenerator.Plan(world, BridgeLibrary, Mixer, Biomes, selection,
                new TownOptions(Town, 5) { Bridges = new BridgeOwners(bridges, roads), ConnectRoads = false });
            result.Ground = 65;
            return result;
        }
        var plan = Plan();

        Assert.Equal(house, Assert.Single(plan.Removed));
        Assert.Contains(stage ? "2 cells left out for bridges" : "4 cells left out for bridges", plan.Warnings);
        foreach (var area in areas)
        {
            Assert.DoesNotContain(plan.Tiles, t => t.Cells.X0 < area.X1 && t.Cells.X1 > area.X0
                && t.Cells.Z0 < area.Z1 && t.Cells.Z1 > area.Z0);
        }
        Assert.NotNull(Covering(plan, 500, 440));

        Assert.False(edits.Run(world, "Cancel town", s =>
        {
            TownGenerator.Apply(world, BridgeLibrary, plan, s);
            throw new OperationCanceledException();
        }));
        AssertRestored();

        plan = Plan();
        Assert.True(edits.Run(world, "Build town", s => TownGenerator.Apply(world, BridgeLibrary, plan, s)));
        Assert.DoesNotContain(world.Prefabs, PlacedPrefab.Of(house).Matches);
        Assert.Equal(records, BridgeRecords());
        Assert.All(pieces, piece => Assert.Single(world.Prefabs, piece.Matches));
        foreach (var area in areas)
            for (int z = area.Z0; z < area.Z1; z++)
                Assert.True(height.AsSpan(z * world.Size + area.X0, area.X1 - area.X0)
                    .SequenceEqual(world.Height.Row(z).Slice(area.X0, area.X1 - area.X0)));
        Assert.NotEqual(height[440 * world.Size + 500], world.Height[500, 440]);

        undo.Undo();
        AssertRestored();
        plan = Plan();
        Assert.True(edits.Run(world, "Build town again", s => TownGenerator.Apply(world, BridgeLibrary, plan, s)));
        Assert.True(edits.Run(world, "Take bridge down", s =>
        {
            if (stage) HighwayStage.TakeDown(world, roads, s);
            else BridgeTool.Remove(world, bridges, bridges.Single(), s);
        }));
        Assert.Empty(roads);
        Assert.Empty(bridges);
        Assert.All(pieces, piece => Assert.DoesNotContain(world.Prefabs, piece.Matches));

        void AssertRestored()
        {
            Assert.Equal(records, BridgeRecords());
            Assert.Equal(height, world.Height.Data);
            Assert.Equal(paint, world.Roads.Data);
            Assert.Equal(before.Count, world.Prefabs.Count);
            Assert.All(before, piece => Assert.Single(world.Prefabs, piece.Matches));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_cell_with_only_a_bridge_ramp_is_left_out_with_replace_off(bool legacy)
    {
        var world = TestWorlds.Flat(1024, roads: true);
        var bridges = new List<PlacedBridge>();
        var edits = new EditRunner(new UndoStack());
        var line = new BridgeLine(true, 375, 460, 12);
        Assert.True(edits.Run(world, "Build bridge", s =>
            BridgeTool.Add(world, BridgeKit.From(BridgeLibrary)!, bridges, line, 44, s, wrecks: false)));
        Assert.True(bridges.Single().StartRampLength > 10);
        if (legacy) bridges.Single().StartRampLength = null;
        var selection = new GridRect(300, 300, 450, 450);
        var plan = TownGenerator.Plan(world, BridgeLibrary, Mixer, Biomes, selection,
            new TownOptions(Town, 5) { Bridges = new BridgeOwners(bridges, null), ReplacePrefabs = false });

        Assert.Empty(plan.Tiles);
        Assert.Empty(plan.Removed);
        Assert.Contains("1 cell left out for bridges", plan.Warnings);
        Assert.DoesNotContain(plan.Warnings, warning => warning.EndsWith("for prefabs"));
    }

    [Theory]
    [InlineData(600, 450, false)]
    [InlineData(600, 600, true)]
    [InlineData(749, 475, true)]
    public void A_drawn_town_keeps_a_full_tile_gap_from_a_generated_town(int x, int z, bool replace)
    {
        var world = TestWorlds.Flat(1500);
        var generated = TownGenerator.PlanCells(world, Library, Mixer, Biomes, [(3, 3)], new HashSet<(int, int)>(),
            new TownOptions(Town, 1));
        var edits = new EditRunner(new UndoStack());
        Assert.True(edits.Run(world, "Build generated town", s => TownGenerator.Apply(world, Library, generated, s)));
        var existing = Assert.Single(world.Prefabs, p => Library.Find(p.Name)!.IsStreetTile);
        var options = new TownOptions(Town, 2) { ReplacePrefabs = replace, ConnectRoads = false };
        var tooClose = TownGenerator.Plan(world, Library, Mixer, Biomes, new GridRect(x, z, x + 150, z + 150), options);

        Assert.Empty(tooClose.Tiles);
        Assert.Empty(tooClose.Removed);
        Assert.Contains(tooClose.Warnings, warning => warning.Contains("150 m gap"));

        var resized = TownGenerator.Plan(world, Library, Mixer, Biomes, new GridRect(600, 450, 900, 600), options);
        var tile = Assert.Single(resized.Tiles);
        Assert.Equal(750, tile.X0);
        Assert.True(edits.Run(world, "Build drawn town", s => TownGenerator.Apply(world, Library, resized, s)));
        Assert.Contains(existing, world.Prefabs);
        AssertTileGround(world, Assert.Single(generated.Tiles), generated.Ground);
    }

    [Fact]
    public void Replacing_a_whole_drawn_town_still_works_but_partial_replacement_keeps_the_gap()
    {
        var world = TestWorlds.Flat(1500);
        var west = StreetTileAt(world, new TownTile(3, 3), 40);
        var east = StreetTileAt(world, new TownTile(4, 3), 40);
        world.Prefabs.AddRange([west, east]);
        var options = new TownOptions(Town, 1) { ReplacePrefabs = true, ConnectRoads = false };

        var partial = TownGenerator.Plan(world, Library, Mixer, Biomes, new GridRect(450, 450, 600, 600), options);
        Assert.Empty(partial.Tiles);
        Assert.Empty(partial.Removed);
        Assert.Contains(partial.Warnings, warning => warning.Contains("150 m gap"));

        var whole = TownGenerator.Plan(world, Library, Mixer, Biomes, new GridRect(450, 450, 750, 600), options);
        Assert.Equal(2, whole.Tiles.Count);
        Assert.Equal([west, east], whole.Removed);
    }

    [Fact]
    public void Cells_start_at_the_selection_corner()
    {
        var world = TestWorlds.Flat(1500);
        // 3 x 2 cells from (100, 70), well off the world's 150 m grid.
        var sel = new GridRect(100, 70, 100 + 450 + 40, 70 + 300 + 20);
        Assert.Equal(6, TownGenerator.CellsIn(world, sel).Count);

        var plan = TownGenerator.Plan(world, Library, Mixer, Biomes, sel, new TownOptions(Town, 1));
        Assert.NotEmpty(plan.Tiles);
        Assert.All(plan.Tiles, t =>
        {
            Assert.Equal(0, (t.X0 - 100) % 150);
            Assert.Equal(0, (t.Z0 - 70) % 150);
        });
        Assert.Contains(plan.Tiles, t => t.X0 == 100);
        Assert.Contains(plan.Tiles, t => t.Z0 + 150 == 370); // the town reaches the selection's north edge
    }

    [Fact]
    public void A_street_tile_placed_by_hand_follows_the_grid_of_the_town_beside_it()
    {
        var world = TestWorlds.Flat(1500);
        var plan = TownGenerator.Plan(world, Library, Mixer, Biomes, new GridRect(100, 70, 550, 370), new TownOptions(Town, 1));
        TownGenerator.Apply(world, Library, plan, new EditSession("Town"));
        var tile = Library.Find("rwg_tile_residential_straight")!;
        // Just east of the town: the tile lines up with it, not with the world's grid.
        var spot = PrefabPlacer.SpotAt(world, Library, tile, 640, 140, 0, out _);
        Assert.Equal(550, world.WorldToGrid(spot.X));
        Assert.Equal(70, world.WorldToGrid(spot.Z));
    }

    [Fact]
    public void Water_cells_are_left_out()
    {
        var world = TestWorlds.Flat(1500);
        world.Water = new Grid<byte>(world.Size, world.Size);
        for (int z = 450; z < 600; z++)
            for (int x = 450; x < 600; x++)
                world.Water[x, z] = 45;
        var plan = TownGenerator.Plan(world, Library, Mixer, Biomes, new GridRect(150, 150, 1200, 1200), new TownOptions(Town, 1));
        Assert.Null(Covering(plan, 500, 500));
        Assert.Contains(plan.Warnings, w => w.Contains("water"));
    }

    [Fact]
    public void Exits_join_the_nearest_road_ahead()
    {
        var world = TestWorlds.Flat(1500);
        world.Roads = new Grid<byte>(world.Size, world.Size);
        // An east-west highway 100 m south of the selection.
        for (int z = 48; z < 52; z++)
            for (int x = 0; x < world.Size; x++)
                world.Roads[x, z] = (byte)RoadType.Asphalt;
        var plan = TownGenerator.Plan(world, Library, Mixer, Biomes, new GridRect(150, 150, 1200, 1200), new TownOptions(Town, 2));

        var south = plan.Tiles.Where(t => t.IsGateway && (t.Exits & 0b0100) != 0 && At(plan, t.Cx, t.Cz - 1) is null).ToList();
        Assert.NotEmpty(south);
        Assert.Contains(plan.Roads, r => r.Points[^1].Y < 52 && r.Type == RoadType.Asphalt);

        TownGenerator.Apply(world, Library, plan, new EditSession("Build town"));
        var exit = south[0].ExitPoint(2);
        Assert.Equal((byte)RoadType.Asphalt, world.Roads[(int)exit.X, (int)exit.Y - 10]);
    }

    private const string NoRoadNear = "no road within 2 km of the town", NoExitFacesRoad = "no town exit faces a road within 2 km";

    /// <summary>The town's exits that lead out of it.</summary>
    private static List<(TownTile Tile, int Dir)> ExitsOut(TownPlan plan) =>
        [.. from t in plan.Tiles from dir in Enumerable.Range(0, 4)
            where (t.Exits & (1 << dir)) != 0 && At(plan, t.Cx + Dirs[dir].X, t.Cz + Dirs[dir].Z) is null
            select (t, dir)];

    private static bool Faces((TownTile Tile, int Dir) exit, Vector2 point) =>
        Vector2.Dot(point - exit.Tile.ExitPoint(exit.Dir), new(Dirs[exit.Dir].X, Dirs[exit.Dir].Z)) > 0;

    private static void AssertNoMissingRoadWarning(TownPlan plan) => Assert.DoesNotContain(plan.Warnings, w => w.Contains("within 2 km"));

    [Fact]
    public void A_road_on_one_side_of_the_town_gives_no_warning_for_the_exits_on_the_other_side()
    {
        var world = TestWorlds.Flat(1500, roads: true);
        Paint(world, new(0, 48, 1500, 52), RoadType.Asphalt);

        var plan = TownGenerator.Plan(world, Library, Mixer, Biomes, new GridRect(150, 150, 1200, 1200), new TownOptions(Town, 2));

        Assert.NotEmpty(plan.Roads);
        Assert.Contains(ExitsOut(plan), e => e.Dir == 0);
        AssertNoMissingRoadWarning(plan);
    }

    [Fact]
    public void A_warning_says_when_no_exit_faces_the_road_near_the_town()
    {
        var world = TestWorlds.Flat(1500, roads: true);
        var selection = new GridRect(150, 150, 1200, 1200);
        var options = new TownOptions(Town, 2);
        // The gateways don't depend on roads. Find a cell without a tile that they all face away from, and put a
        // short piece of road in it.
        var before = TownGenerator.Plan(world, Library, Mixer, Biomes, selection, options);
        var exits = ExitsOut(before);
        Assert.NotEmpty(exits);
        var (x, z) = (from cz in Enumerable.Range(0, 7) from cx in Enumerable.Range(0, 7)
                      let middle = (X: 225 + cx * 150, Z: 225 + cz * 150)
                      where Covering(before, middle.X, middle.Z) is null && !exits.Any(e => Faces(e, new(middle.X, middle.Z)))
                      select middle).First();
        Paint(world, new(x - 4, z - 4, x + 4, z + 4), RoadType.Gravel);

        var plan = TownGenerator.Plan(world, Library, Mixer, Biomes, selection, options);

        Assert.Empty(plan.Roads);
        Assert.Contains(NoExitFacesRoad, plan.Warnings);
        Assert.DoesNotContain(NoRoadNear, plan.Warnings);
    }

    [Fact]
    public void A_warning_says_when_there_is_no_road_near_the_town()
    {
        var world = TestWorlds.Flat(1500);

        var plan = TownGenerator.Plan(world, Library, Mixer, Biomes, new GridRect(150, 150, 1200, 1200), new TownOptions(Town, 2));

        Assert.Contains(NoRoadNear, plan.Warnings);
        Assert.DoesNotContain(NoExitFacesRoad, plan.Warnings);
    }

    [Fact]
    public void A_road_in_the_corner_of_the_search_square_is_not_near_the_town()
    {
        var world = TestWorlds.Flat(3200, roads: true);
        var selection = new GridRect(150, 150, 1200, 1200);
        Paint(world, new(3000, 3000, 3008, 3008), RoadType.Asphalt);

        var plan = TownGenerator.Plan(world, Library, Mixer, Biomes, selection, new TownOptions(Town, 2));

        Assert.True(plan.Bounds.X1 + TownGenerator.RoadSearch > 3008 && plan.Bounds.Z1 + TownGenerator.RoadSearch > 3008);
        Assert.Contains(NoRoadNear, plan.Warnings);
        Assert.DoesNotContain(NoExitFacesRoad, plan.Warnings);
    }

    [Fact]
    public void Only_the_blocked_warning_shows_when_prefabs_cut_the_town_off_from_the_road()
    {
        var world = TestWorlds.Flat(1500, roads: true);
        Paint(world, new(0, 48, 1500, 52), RoadType.Asphalt);
        // A row of houses right across the world, between the road and the town.
        for (int x = 0; x < 1500; x += 25)
            world.Prefabs.Add(new PrefabInstance { Name = "house_02", Position = new Int3(world.GridToWorld(x), 40, world.GridToWorld(150)) });

        var plan = TownGenerator.Plan(world, Library, Mixer, Biomes, new GridRect(150, 300, 1200, 1200), new TownOptions(Town, 2));

        Assert.Empty(plan.Roads);
        Assert.Contains(ExitsOut(plan), e => !Faces(e, new Vector2(750, 51)));
        Assert.Contains(plan.Warnings, w => w.EndsWith("left unjoined: prefabs or another town are in the way"));
        AssertNoMissingRoadWarning(plan);
    }

    [Fact]
    public void Link_roads_route_clear_of_a_stage_bridge_between_a_town_and_a_road()
    {
        var world = TestWorlds.Flat(1500, roads: true);
        var edits = new EditRunner(new UndoStack());
        Assert.True(edits.Run(world, "Build highway", s =>
            RoadOp.Draw(world, new RoadPath([new(10, 50), new(1490, 50)], RoadType.Asphalt, 9), s)));
        var selection = new GridRect(150, 300, 1200, 1200);
        var options = new TownOptions(Town, 2);
        var before = TownGenerator.Plan(world, BridgeLibrary, Mixer, Biomes, selection, options);
        var direct = before.Roads.First(r => r.Points[^1].Y < 60);
        int exitX = (int)direct.Points[0].X;

        var roads = new List<HighwayRoad>();
        var line = new BridgeLine(false, 175, exitX - 90, 20);
        Assert.True(edits.Run(world, "Build stage bridge", s =>
        {
            s.TouchList(roads, r => r.Clone(), line.Rect);
            roads.Add(BridgeOp.Build(world, new BridgePlan(BridgeKit.From(BridgeLibrary)!,
                line.AlongZ, line.Line, line.Start, line.Pieces, 44), s));
        }));
        var plan = TownGenerator.Plan(world, BridgeLibrary, Mixer, Biomes, selection,
            options with { Bridges = new BridgeOwners([], roads) });

        Assert.NotEmpty(plan.Roads);
        Assert.DoesNotContain(plan.Roads, road => road.Points.SequenceEqual(direct.Points));
        var deck = line.Rect;
        foreach (var road in plan.Roads)
        {
            float margin = road.Radius + road.BlendDistance;
            Assert.DoesNotContain(RoadOp.Centreline(road.Points, RoadOp.CornerRounding(road.Type)),
                p => p.X > deck.X0 - margin && p.X < deck.X1 + margin && p.Y > deck.Z0 - margin && p.Y < deck.Z1 + margin);
        }
    }

    [Fact]
    public void A_town_can_link_to_the_ramp_of_a_bridge()
    {
        var world = TestWorlds.Flat(1500, roads: true);
        var bridges = new List<PlacedBridge>();
        var line = new BridgeLine(false, 200, 750, 12);
        Assert.True(new EditRunner(new UndoStack()).Run(world, "Build bridge", s =>
            BridgeTool.Add(world, BridgeKit.From(BridgeLibrary)!, bridges, line, 44, s, wrecks: false)));
        var plan = TownGenerator.Plan(world, BridgeLibrary, Mixer, Biomes, new GridRect(300, 300, 900, 900),
            new TownOptions(Town, 2) { Bridges = new BridgeOwners(bridges, null) });

        // The ramp is the only road in the world.
        Assert.NotEmpty(plan.Roads);
        var link = plan.Roads[0];
        Assert.InRange(link.Points[^1].X, line.Start - bridges.Single().StartRampLength!.Value - 7,
            line.End + bridges.Single().EndRampLength!.Value + 7);
        Assert.InRange(link.Points[^1].Y, line.Rect.Z0, line.Rect.Z1);
    }

    [Theory]
    [InlineData(220, 300)]
    [InlineData(200, 320)]
    [InlineData(240, 380)]
    [InlineData(200, 300)]
    [InlineData(215, 550)]
    [InlineData(228, 550)]
    public void Link_roads_leave_the_ground_of_a_ramp_and_its_banks_alone(int z, int start)
    {
        var line = new BridgeLine(false, z, start, 12);
        var (plain, _) = Build(links: false);
        var (linked, bridge) = Build(links: true);

        // The tiles blend the ground round the bridge too, so compare with the same town without its links.
        const int bank = 6;
        for (int gz = line.Rect.Z0 - bank; gz < line.Rect.Z1 + bank; gz++)
            for (int x = line.Start - (int)bridge.StartRampLength!.Value; x < line.End + (int)bridge.EndRampLength!.Value; x++)
            {
                bool onRamp = gz >= line.Rect.Z0 && gz < line.Rect.Z1;
                // The bank ends before the foot of the ramp, where a link can join.
                bool raised = x > line.Start - bridge.StartRampLength.Value / 2 && x < line.End + bridge.EndRampLength.Value / 2;
                if (!onRamp && !raised) continue;
                Assert.Equal(plain.Height[x, gz], linked.Height[x, gz]);
                Assert.Equal(plain.Roads![x, gz], linked.Roads![x, gz]);
            }

        // Nor does a link that joins or passes the ramp leave a step at its edge.
        for (int x = line.Start - (int)bridge.StartRampLength!.Value - 7; x < line.End + (int)bridge.EndRampLength!.Value + 7; x++)
            foreach (int gz in new[] { line.Rect.Z0 - 1, line.Rect.Z1 - 1 })
                Assert.InRange(Step(linked, x, gz) - Step(plain, x, gz), -100, 0.5f);

        static float Step(World world, int x, int gz) =>
            MathF.Abs(World.HeightToMetres(world.Height[x, gz]) - World.HeightToMetres(world.Height[x, gz + 1]));

        (World World, PlacedBridge Bridge) Build(bool links)
        {
            var world = TestWorlds.Flat(1500, roads: true);
            RoadOp.Draw(world, new RoadPath([new(10, 60), new(1490, 60)], RoadType.Gravel, 4.5f), new EditSession("Road", world));
            var bridges = new List<PlacedBridge>();
            BridgeTool.Add(world, BridgeKit.From(BridgeLibrary)!, bridges, line, 44, new EditSession("Bridge", world), wrecks: false);
            var plan = TownGenerator.Plan(world, BridgeLibrary, Mixer, Biomes, new GridRect(300, 300, 900, 900),
                new TownOptions(Town, 2) { Bridges = new BridgeOwners(bridges, null) });
            Assert.NotEmpty(plan.Roads);
            if (!links) plan.Roads.Clear();
            TownGenerator.Apply(world, BridgeLibrary, plan, new EditSession("Town", world));
            return (world, bridges.Single());
        }
    }

    [Fact]
    public void Link_roads_copy_the_surface_and_width_of_the_road_they_join()
    {
        var world = TestWorlds.Flat(1500);
        // A narrow gravel road 100 m south of a town that would otherwise get 9 m asphalt.
        RoadOp.Draw(world, new RoadPath([new(0, 50), new(world.Size, 50)], RoadType.Gravel, 3f, Grade: false), new EditSession("Road"));
        var plan = TownGenerator.Plan(world, Library, Mixer, Biomes, new GridRect(150, 150, 1200, 1200), new TownOptions(Town, 2));

        Assert.NotEmpty(plan.Roads);
        Assert.All(plan.Roads, r =>
        {
            Assert.Equal(RoadType.Gravel, r.Type);
            Assert.Equal(3f, r.Radius);
        });
    }

    /// <summary>A library with one trader, tagged so a district would pick it if traders were left to chance.</summary>
    private static PrefabLibrary WithTrader(int size, string tag = "residential") => PrefabLibrary.Of(MakeLibrary()
        .Append(new PrefabInfo("trader_test", "POIs", new Int3(size, 20, size), -1, 0, 1, [tag], null)).ToList());

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void A_town_gets_the_number_of_traders_asked_for(int traders)
    {
        var plan = TownGenerator.Plan(TestWorlds.Flat(1500), WithTrader(20), Mixer, Biomes, new GridRect(150, 150, 1200, 1200),
            new TownOptions(Town, 3) { Traders = traders });
        Assert.Equal(traders, plan.TraderCount);
        Assert.Equal(traders, plan.Prefabs.Count(p => p.Name == "trader_test"));
    }

    [Fact]
    public void A_small_town_gets_its_trader_near_the_middle()
    {
        // A trader no district asks for, which RWG's picks would never place.
        var plan = TownGenerator.Plan(TestWorlds.Flat(1500), WithTrader(24, "trader"), Mixer, Biomes, new GridRect(150, 150, 450, 450),
            new TownOptions(Town, 3));
        var trader = Assert.Single(plan.Prefabs, p => p.Name == "trader_test");
        var bounds = plan.Bounds;
        var world = TestWorlds.Flat(1500);
        float dx = world.WorldToGrid(trader.Position.X) + 12 - (bounds.X0 + bounds.X1) / 2f;
        float dz = world.WorldToGrid(trader.Position.Z) + 12 - (bounds.Z0 + bounds.Z1) / 2f;
        Assert.True(MathF.Sqrt(dx * dx + dz * dz) < 150, $"trader {dx}, {dz} from the middle");
    }

    [Fact]
    public void Traders_are_spread_apart()
    {
        var plan = TownGenerator.Plan(TestWorlds.Flat(1500), WithTrader(20), Mixer, Biomes, new GridRect(150, 150, 1200, 1200),
            new TownOptions(Town, 3) { Traders = 3 });
        var spots = plan.Prefabs.Where(p => p.Name == "trader_test").Select(p => new Vector2(p.Position.X, p.Position.Z)).ToList();
        Assert.Equal(3, spots.Count);
        for (int i = 0; i < spots.Count; i++)
            for (int j = i + 1; j < spots.Count; j++)
                Assert.True(Vector2.Distance(spots[i], spots[j]) > 150, $"traders {i} and {j} are {Vector2.Distance(spots[i], spots[j]):0} m apart");
    }

    [Fact]
    public void A_warning_says_when_no_lot_is_big_enough_for_a_trader()
    {
        var plan = TownGenerator.Plan(TestWorlds.Flat(1500), WithTrader(60), Mixer, Biomes, new GridRect(150, 150, 450, 450),
            new TownOptions(Town, 3) { Traders = 2 });
        Assert.Equal(0, plan.TraderCount);
        Assert.Contains(plan.Warnings, w => w.Contains("no lot in this town is big enough"));
    }

    [Fact]
    public void Link_roads_can_match_the_street_they_leave_from()
    {
        // Every tile's blocks are a 10 m asphalt cross through its middle, so each exit has a 10 m street.
        string dir = Directory.CreateTempSubdirectory("mapeditor-tiles-").FullName;
        try
        {
            var library = PrefabLibrary.Of(MakeLibrary(dir).ToList());
            foreach (var info in library.All.Where(p => p.IsStreetTile))
            {
                using (var w = new BinaryWriter(File.Create(Path.Combine(dir, info.Name + ".tts"))))
                {
                    w.Write("tts\0"u8);
                    w.Write(19u);
                    w.Write((short)150);
                    w.Write((short)1);
                    w.Write((short)150);
                    for (int z = 0; z < 150; z++)
                        for (int x = 0; x < 150; x++)
                            w.Write(x is >= 70 and < 80 || z is >= 70 and < 80 ? 2u : 1u);
                }
                using (var w = new BinaryWriter(File.Create(Path.Combine(dir, info.Name + ".blocks.nim")), System.Text.Encoding.UTF8))
                {
                    w.Write(1);
                    w.Write(2);
                    w.Write(1);
                    w.Write("terrDirt");
                    w.Write(2);
                    w.Write("terrAsphalt");
                }
            }

            var world = TestWorlds.Flat(1500);
            RoadOp.Draw(world, new RoadPath([new(0, 50), new(world.Size, 50)], RoadType.Gravel, 3f, Grade: false), new EditSession("Road"));
            var selection = new GridRect(150, 150, 1200, 1200);
            var joined = TownGenerator.Plan(world, library, Mixer, Biomes, selection, new TownOptions(Town, 2));
            var street = TownGenerator.Plan(world, library, Mixer, Biomes, selection, new TownOptions(Town, 2) { LinkStyle = LinkRoadStyle.Tile });

            Assert.NotEmpty(street.Roads);
            Assert.All(joined.Roads, r => Assert.Equal((RoadType.Gravel, 3f), (r.Type, r.Radius)));
            Assert.All(street.Roads, r => Assert.Equal((RoadType.Asphalt, 5f), (r.Type, r.Radius)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void A_tile_street_counts_its_shoulder_but_not_gravel_beside_it()
    {
        // A north-south street at the south edge: 14 m asphalt, 1 m gravel shoulders, then a wide gravel verge east.
        var pixels = new uint[150 * 150];
        uint asphalt = 0xFF3C3C40, gravel = 0xFFB49A6A;
        for (int row = 0; row < 150; row++)
            for (int x = 0; x < 150; x++)
                pixels[row * 150 + x] = x switch
                {
                    >= 68 and < 82 => asphalt,
                    67 or 82 => gravel,
                    > 82 and < 110 => gravel,
                    _ => 0,
                };
        var street = TownGenerator.StreetAcross(new PrefabTopView(150, 150, pixels), 2);
        Assert.Equal((RoadType.Asphalt, 8f), street);
    }

    [Theory]
    [InlineData(RoadType.Asphalt, 9f, 0f)]
    [InlineData(RoadType.Asphalt, 9f, 0.6f)]
    [InlineData(RoadType.Gravel, 4.5f, 0f)]
    [InlineData(RoadType.Gravel, 2.5f, 1.1f)]
    public void A_painted_road_is_measured_from_its_pixels(RoadType type, float radius, float angle)
    {
        var world = TestWorlds.Flat(600);
        var dir = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
        var centre = new Vector2(300, 300);
        RoadOp.Draw(world, new RoadPath([centre - dir * 250, centre + dir * 250], type, radius, Grade: false), new EditSession("Road"));

        // Measured from a pixel at the road's edge, as the link roads do.
        var across = new Vector2(-dir.Y, dir.X);
        var edge = centre + across * (radius - 0.5f);
        var measured = TownGenerator.MeasureRoad(world.Roads!, new Vector2(MathF.Floor(edge.X), MathF.Floor(edge.Y)));

        Assert.NotNull(measured);
        Assert.Equal(type, measured.Value.Type);
        Assert.InRange(measured.Value.Radius, radius - 0.5f, radius + 0.5f);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Link_roads_keep_out_of_a_neighbouring_town(int seed)
    {
        var world = TestWorlds.Flat(1500);
        world.Roads = new Grid<byte>(world.Size, world.Size);
        // An east-west highway south of both towns; the first town sits between it and the second.
        for (int z = 48; z < 52; z++)
            for (int x = 0; x < world.Size; x++)
                world.Roads[x, z] = (byte)RoadType.Asphalt;
        var first = TownGenerator.Plan(world, Library, Mixer, Biomes, new GridRect(150, 150, 1200, 600), new TownOptions(Town, seed));
        TownGenerator.Apply(world, Library, first, new EditSession("First town"));

        var second = TownGenerator.Plan(world, Library, Mixer, Biomes, new GridRect(150, 600, 1200, 1200),
            new TownOptions(Town, seed) { ReplacePrefabs = false });
        Assert.NotEmpty(second.Tiles);
        var firstCells = first.Tiles.Select(t => t.Cells).ToList();
        foreach (var road in second.Roads)
            foreach (var p in RoadOp.Centreline(road.Points, RoadOp.CornerRounding(road.Type)))
                Assert.DoesNotContain(firstCells, c => p.X > c.X0 - road.Radius && p.X < c.X1 + road.Radius
                                                       && p.Y > c.Z0 - road.Radius && p.Y < c.Z1 + road.Radius);
    }

    [Fact]
    public void A_roadside_stop_is_one_gateway_running_toward_the_road()
    {
        var world = TestWorlds.Flat(1500);
        world.Roads = new Grid<byte>(world.Size, world.Size);
        for (int z = 0; z < world.Size; z++) world.Roads[1000, z] = (byte)RoadType.Gravel; // a road to the east
        var roadside = Mixer.Townships.First(t => t.Name == "roadside");
        var plan = TownGenerator.Plan(world, Library, Mixer, Biomes, new GridRect(600, 600, 750, 750), new TownOptions(roadside, 1));
        var tile = Assert.Single(plan.Tiles);
        Assert.True(tile.IsGateway);
        Assert.Equal(0b1010, tile.Exits);
    }

    [Fact]
    public void The_default_township_suits_the_biome_and_size()
    {
        Assert.Equal("town", TownGenerator.DefaultTownship(Mixer, "desert", 20)!.Name);
        Assert.Equal("roadside", TownGenerator.DefaultTownship(Mixer, "forest", 1)!.Name);
        Assert.Equal("forest", TownGenerator.BiomeTag("pine_forest"));
        Assert.Equal("burntforest", TownGenerator.BiomeTag("burnt_forest"));
    }

    [Fact]
    public void The_default_township_of_a_box_follows_a_repaint_of_its_biome_and_its_undo()
    {
        var world = TestWorlds.Flat(2048);
        world.Biomes = new IndexedLayer(new Grid<byte>(256, 256), [BiomeLayout.DesertColor]);
        var settings = new GeneratorSettings { BiomeMode = TerrainBiomeMode.OneBiome, OneBiomeColor = BiomeLayout.SnowColor };
        var stages = new GeneratorStages(world, settings, new GeneratorData(StampLibrary.Empty, Mixer, Library, Biomes));
        var box = new GridRect(600, 600, 1200, 1200);
        string Default() => TownGenerator.DefaultTownshipIn(world, Biomes, Mixer, box)!.Name;
        Assert.Equal("town", Default());

        var undo = new UndoStack();
        Assert.True(new EditRunner(undo).Run(world, "Repaint biomes", s => stages.RepaintBiomes(s, cancel: TestContext.Current.CancellationToken)));
        Assert.Equal("roadside", Default()); // only the desert has towns here

        undo.Undo();
        Assert.Equal("town", Default());
        undo.Redo();
        Assert.Equal("roadside", Default());
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(74, 0)]
    [InlineData(76, 150)]
    [InlineData(1234.5, 1200)]
    [InlineData(-40, 0)]
    [InlineData(8190, 8100)]
    public void Drawn_towns_start_on_the_shared_tile_grid(double metres, int expected) =>
        Assert.Equal(expected, TownGenerator.NearestGridLine(metres, 8192));
}
