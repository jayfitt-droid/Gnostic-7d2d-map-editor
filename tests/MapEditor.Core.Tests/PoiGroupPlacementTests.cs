using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class PoiGroupPlacementTests
{
    private static readonly PrefabInfo Shop = new("shop", "", new(16, 10, 40), -3, 0, 0, [], null);
    private static readonly PrefabInfo Tile = Shop with { Name = "rwg_tile_test", YOffset = -5 };
    private static readonly PrefabInfo Part = Shop with { Name = "part", Size = new(2, 2, 2), Tags = ["part"] };
    private static readonly PrefabInfo Bridge = Shop with { Name = "bridge_test", Size = new(2, 2, 2) };
    private static readonly PrefabLibrary Library = PrefabLibrary.Of([Shop, Tile, Part, Bridge]);

    [Fact]
    public void Reader_preserves_box_y_normalizes_turns_and_keeps_file_order()
    {
        string path = Path.Combine(Path.GetTempPath(), $"rwg_group_airport_TraderBob-{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(path, """
                <prefabs>
                  <decoration name="shop" position="-80,49,9" rotation="4" y_is_groundlevel="true"/>
                  <decoration name="rwg_tile_test" position="-80,46,9"/>
                  <decoration name="part" position="1,2,3" rotation="-1"/>
                  <decoration name="lost" position="2,1,3"/>
                  <decoration name="Lost" position="2,1,3"/>
                  <decoration name="shop" position="unreadable"/>
                  <decoration position="1,2,3"/>
                </prefabs>
                """);
            var read = PoiGroupFile.Read(Path.Combine(Path.GetDirectoryName(path)!, ".", Path.GetFileName(path)));
            Assert.Equal(path, read.Path);
            Assert.StartsWith("Airport Trader Bob", read.Name);
            Assert.Equal(new Int3(-80, 49, 9), read.Pieces[0].Position);
            Assert.Equal([0, 0, 3, 0, 0], read.Pieces.Select(p => p.Rotation));
            var group = new PoiGroup(read, Library);
            Assert.Equal(50, group.Ground);
            Assert.Equal(2, group.MissingCount);
            Assert.Single(group.MissingNames);
            Assert.Equal(["shop", "rwg_tile_test", "part"], group.Layout(0).Members.Select(m => m.Info.Name));
            File.WriteAllText(path, "<broken");
            Assert.Throws<System.Xml.XmlException>(() => PoiGroupFile.Read(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Scan_reads_both_mod_locations_and_counts_unreadable_groups()
    {
        var scratch = Directory.CreateTempSubdirectory("poi-groups-");
        try
        {
            string install = Path.Combine(scratch.FullName, "game");
            string user = Path.Combine(scratch.FullName, "user");
            var config = Directory.CreateDirectory(Path.Combine(install, "Data", "Config"));
            File.WriteAllText(Path.Combine(config.FullName, "biomes.xml"), "<biomes/>");
            File.WriteAllText(Path.Combine(config.FullName, "rwgmixer.xml"), "<rwgmixer/>");
            var first = Directory.CreateDirectory(Path.Combine(install, "Mods", "First_Mod"));
            var second = Directory.CreateDirectory(Path.Combine(user, "Mods", "Another_Mod"));
            File.WriteAllText(Path.Combine(first.FullName, "ModInfo.xml"), """<xml><Name value="First"/><DisplayName value="First display"/></xml>""");
            File.WriteAllText(Path.Combine(second.FullName, "ModInfo.xml"), "<xml/>");
            var groups = Directory.CreateDirectory(Path.Combine(first.FullName, "Prefabs", "RWGGroups"));
            var others = Directory.CreateDirectory(Path.Combine(second.FullName, "GroupPOIs"));
            File.WriteAllText(Path.Combine(groups.FullName, "rwg_group_demo.xml"), "<prefabs/>");
            File.WriteAllText(Path.Combine(others.FullName, "rwg_group_second.xml"), "<prefabs/>");
            File.WriteAllText(Path.Combine(others.FullName, "rwg_group_broken.xml"), "<prefabs>");
            File.WriteAllText(Path.Combine(others.FullName, "rwg_group_wrong_root.xml"), "<map_info/>");
            File.WriteAllText(Path.Combine(others.FullName, "rwg_group_settings.txt"), "settings");

            var scan = PoiGroupFile.Scan(GameInstall.Open(install, user));
            Assert.Equal(2, scan.Skipped);
            Assert.Equal(["First display", "Another Mod"], scan.Files.Select(f => f.Mod));
        }
        finally { scratch.Delete(recursive: true); }
    }

    [Fact]
    public void Ground_falls_back_to_non_parts_then_parts_and_breaks_ties_toward_lower_level()
    {
        Assert.Equal(43, Group(new("shop", new(0, 41, 0), 0), new("shop", new(2, 51, 1), 0),
            new("part", new(0, 70, 0), 0), new("part", new(3, 70, 0), 0)).Ground);
        Assert.Equal(72, Group(new PoiGroupPiece("part", new(0, 70, 0), 0)).Ground);
    }

    [Fact]
    public void Site_closes_a_small_gap_and_rotates_with_its_members()
    {
        var group = Group(new("shop", new(-200, 38, -20), 0), new("shop", new(-160, 38, -20), 0),
            new("shop", new(-60, 38, -20), 0));
        var a = group.Layout(0);
        var cells = Cells(a);
        Assert.Contains((26, 20), cells);
        Assert.DoesNotContain((100, 20), cells);
        for (int turn = 1; turn <= 4; turn++)
        {
            var b = group.Layout(turn);
            cells = cells.Select(c => (a.Depth - 1 - c.Z, c.X)).ToHashSet();
            Assert.True(cells.SetEquals(Cells(b)));
            for (int i = 0; i < b.Members.Count; i++)
            {
                var r = a.Members[i].Bounds;
                Assert.Equal(new GridRect(a.Depth - r.Z1, r.X0, a.Depth - r.Z0, r.X1), b.Members[i].Bounds);
                Assert.Equal(turn & 3, b.Members[i].Rotation);
            }
            a = b;
        }
        Assert.Same(group.Layout(0), group.Layout(4));
    }

    [Fact]
    public void Plan_uses_the_rounded_median_and_reports_both_earth_volumes_and_water()
    {
        var world = TestWorlds.Flat(256, 48.1f, water: true);
        var group = Group(new PoiGroupPiece("shop", new(-300, 34, 20), 0));
        var placer = new PoiGroupPlacer(world, Library);
        for (int z = 108; z < 148; z++)
        {
            world.Height.Row(z)[120..124].Fill(World.MetresToHeight(38));
            world.Height.Row(z)[132..136].Fill(World.MetresToHeight(68));
            world.Water!.Row(z)[120..124].Fill(42);
        }
        var plan = placer.Plan(group, 128, 128, 0);
        Assert.Null(plan.Blocked);
        Assert.Equal(48, plan.Ground);
        Assert.Equal(12, plan.Delta);
        Assert.Equal(1600, plan.Fill);
        Assert.InRange(plan.Cut, 3230, 3235);
        Assert.Equal(20, plan.DeepestCut);
        Assert.Equal(10, plan.HighestFill);
        Assert.Equal(25, plan.WetPercent);
        string facts = ToolCardText.Plain(ToolCardText.GroupFacts(group, plan));
        Assert.Contains("1 piece · 16 × 40 m", facts);
        Assert.Contains("Cut 3,230 m³, up to 20 m deep", facts);
        Assert.Contains("Fill 1,600 m³, up to 10 m high", facts);
        Assert.Contains("25% under water", facts);

        world.Height.Row(108)[120..136].Fill(World.MetresToHeight(49));
        Assert.Equal(48, placer.Plan(group, 128, 128, 0).Ground);
    }

    [Fact]
    public void Tile_centres_bridges_stored_footprints_and_low_pieces_control_placement()
    {
        var world = TestWorlds.Flat(256);
        var group = Group(new("rwg_tile_test", new(-800, 36, 0), 0), new("shop", new(-780, 38, 0), 0));
        var placer = new PoiGroupPlacer(world, Library, [new("old", new(24, 10, 10), 0, 0, [], 0, false, false, false)]);
        var street = Add(world, Tile.Name, -27, -20);
        Assert.Contains(street.Name, placer.Plan(group, 128, 128, 0).Blocked);
        street.Position = street.Position with { X = -18 };
        var bridge = Add(world, Bridge.Name, -16, -10);
        Assert.Contains("bridge", placer.Plan(group, 128, 128, 0).Blocked);
        world.Prefabs.Remove(bridge);
        var old = Add(world, "old", -40, -19);
        var part = Add(world, Part.Name, -37, -18);
        var plan = placer.Plan(group, 128, 128, 0);
        Assert.Null(plan.Blocked);
        Assert.Contains(street, plan.Replaced.Keys);
        Assert.Contains(old, plan.Replaced.Keys);
        Assert.Contains(part, plan.Replaced.Keys);
        Assert.Contains("outside the map", placer.Plan(group, 5, 5, 1).Blocked);
        Assert.Contains("no available prefabs", placer.Plan(Group(new PoiGroupPiece("missing", new(0, 0, 0), 0)), 128, 128, 0).Blocked);
        world.Prefabs.Clear();
        var low = Group(new("rwg_tile_test", new(0, 100, 0), 0), new("shop", new(0, 2, 0), 0));
        Assert.Contains("under 2 m", placer.Plan(low, 128, 128, 0).Blocked);
    }

    [Fact]
    public void Place_preserves_order_and_relative_box_heights_and_undo_restores_terrain_and_contents()
    {
        var world = TestWorlds.Flat(256, roads: true);
        var group = Group(new("shop", new(-200, 42, -80), 0), new("rwg_tile_test", new(-200, 35, -80), 0),
            new("shop", new(-160, 38, -80), 0), new("lost", new(-150, 40, -80), 0));
        var old = Add(world, Shop.Name, -24, -17);
        var part = Add(world, Part.Name, -20, -12);
        var protectedPoi = Add(world, Shop.Name, -8, 23);
        int edge = 148;
        for (int z = edge; z < 256; z++) world.Height.Row(z).Fill(World.MetresToHeight(60));
        // A bump inside the site, which placing must level.
        world.Height[128, 128] = World.MetresToHeight(50);
        world.Roads![120, 112] = (byte)RoadType.Asphalt;
        world.Roads[140, 155] = (byte)RoadType.Asphalt;
        var before = (ushort[])world.Height.Data.Clone();
        var placer = new PoiGroupPlacer(world, Library);
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        PoiGroupPlacement? result = null;

        Assert.False(edits.Run(world, "Aborted group", s =>
        {
            placer.Place(group, 128, 128, 0, s);
            throw new OperationCanceledException();
        }));
        Assert.Equal(before, world.Height.Data);
        Assert.Equal([old.Name, part.Name, protectedPoi.Name], world.Prefabs.Select(p => p.Name));
        Assert.False(undo.CanUndo);

        Assert.True(edits.Run(world, "Place group", s => result = placer.Place(group, 128, 128, 0, s)));
        Assert.NotNull(result);
        Assert.Equal(2, result.Replaced);
        Assert.Equal(40, result.Ground);
        Assert.Equal(["shop", "rwg_tile_test", "shop"], result.Placed.Select(p => p.Name));
        Assert.Equal([43, 36, 39], result.Placed.Select(p => p.Position.Y));
        Assert.All(result.Placed, p => Assert.False(p.GroundLevel));
        Assert.Equal(40, World.HeightToMetres(world.Height[128, 128]));
        Assert.Equal(60, World.HeightToMetres(world.Height[120, 155]));
        Assert.Equal(60, World.HeightToMetres(world.Height[140, 155]));
        Assert.InRange(World.HeightToMetres(world.Height[145, 168]), 40.1f, 59.9f);
        Assert.Equal((byte)RoadType.Asphalt, world.Roads[120, 112]);

        string path = Path.GetTempFileName();
        try
        {
            WorldXml.WritePrefabs(path, result.Placed, Library);
            var fromFile = WorldXml.ReadPrefabs(path);
            Assert.All(fromFile, p => Assert.True(p.GroundLevel));
            Assert.All(fromFile, p => Assert.Null(p.Group));
            var reopened = TestWorlds.Flat(256);
            reopened.Prefabs.AddRange(fromFile);
            GroundLevel.Resolve(reopened, Library);
            Assert.Equal(result.Placed.Select(p => p.Position), reopened.Prefabs.Select(p => p.Position));
        }
        finally { File.Delete(path); }

        Assert.NotNull(undo.Undo());
        Assert.Equal(before, world.Height.Data);
        Assert.Equal([old.Name, part.Name, protectedPoi.Name], world.Prefabs.Select(p => p.Name));
        Assert.False(undo.CanUndo);
        Assert.NotNull(undo.Redo());
        Assert.Equal(4, world.Prefabs.Count);
    }

    [Fact]
    public void Place_checks_again_and_a_replaced_tile_cannot_carry_a_bridge_away()
    {
        var world = TestWorlds.Flat(256);
        var group = Group(new PoiGroupPiece(Tile.Name, new(0, 36, 0), 0));
        var existing = Add(world, Tile.Name, -8, -35);
        var placer = new PoiGroupPlacer(world, Library);
        Assert.Null(placer.Plan(group, 128, 128, 0).Blocked);
        // The bridge sits outside the site, but on the street tile that the group would replace.
        var bridge = Add(world, Bridge.Name, 0, -30);
        Assert.Equal("The group would replace part of a bridge.", placer.Plan(group, 128, 128, 0).Blocked);
        var edits = new EditRunner(new UndoStack());
        Assert.False(edits.Run(world, "Blocked", s => placer.Place(group, 128, 128, 0, s)));
        Assert.Equal([existing, bridge], world.Prefabs);
    }

    [Fact]
    public void Replacing_an_identical_wilderness_prefab_detaches_its_record_and_undo_restores_it()
    {
        var world = TestWorlds.Flat(256);
        var old = Add(world, Shop.Name, -8, -20);
        old.Position = old.Position with { Y = 38 };
        var wilderness = new List<WildernessPoi> { new() { Drawn = true, Prefabs = [PlacedPrefab.Of(old)] } };
        var group = Group(new PoiGroupPiece(Shop.Name, new(0, 38, 0), 0));
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        Assert.True(edits.Run(world, "Replace", s => new PoiGroupPlacer(world, Library).Place(group, 128, 128, 0, s, wilderness)));
        Assert.Empty(Assert.Single(wilderness).Prefabs);
        Assert.Equal(old.Position, Assert.Single(world.Prefabs).Position);
        Assert.True(edits.Run(world, "Take down wilderness", s => WildernessStage.TakeDown(world, wilderness, s)));
        Assert.Single(world.Prefabs);
        Assert.NotNull(undo.Undo());
        Assert.NotNull(undo.Undo());
        Assert.True(Assert.Single(Assert.Single(wilderness).Prefabs).Matches(Assert.Single(world.Prefabs)));
    }

    [Fact]
    public void Taking_down_a_replaced_wilderness_poi_leaves_the_groups_ground_level()
    {
        // The POI levelled this ground from 45 m to 40 m, the height the group levels to as well.
        var world = TestWorlds.Flat(256);
        var old = Add(world, Shop.Name, -8, -20);
        var cells = PrefabPlacer.Footprint(world, old, Library);
        var outside = new GridRect(cells.X1 + 20, cells.Z0, cells.X1 + 24, cells.Z1);
        var both = cells.Union(outside);
        for (int z = both.Z0; z < both.Z1; z++) world.Height.Row(z)[both.X0..both.X1].Fill(World.MetresToHeight(45));
        var poi = new WildernessPoi { Drawn = true, Prefabs = [PlacedPrefab.Of(old)] };
        poi.Ground = GroundRecord.Capture(world, [both], () =>
        {
            for (int z = both.Z0; z < both.Z1; z++) world.Height.Row(z)[both.X0..both.X1].Fill(World.MetresToHeight(40));
        });
        var wilderness = new List<WildernessPoi> { poi };
        var edits = new EditRunner(new UndoStack());
        Assert.True(edits.Run(world, "Place", s => new PoiGroupPlacer(world, Library)
            .Place(Group(new PoiGroupPiece(Shop.Name, new(0, 38, 0), 0)), 128, 128, 0, s, wilderness)));
        Assert.True(edits.Run(world, "Take down", s => WildernessStage.TakeDown(world, wilderness, s)));

        Assert.Equal(40, World.HeightToMetres(world.Height[128, 128]));
        Assert.InRange(World.HeightToMetres(world.Height[outside.X0, 128]), 40.1f, 44.9f); // fresh blend on the restored ground
        Assert.True(edits.Run(world, "Delete", s => Assert.Null(new PrefabGroup(world, Library, world.Prefabs, []).Delete(s))));
        Assert.Equal(45, World.HeightToMetres(world.Height[outside.X0, 128]));
    }

    [Fact]
    public void Prefab_sources_turned_off_leave_out_mod_groups_and_mod_pieces()
    {
        string root = Path.Combine(Path.GetTempPath(), "poi-group-sources-" + Guid.NewGuid().ToString("N"));
        try
        {
            string game = Path.Combine(root, "game"), mod = Path.Combine(game, "Mods", "Big");
            WritePrefab(Path.Combine(game, "Data", "Prefabs", "POIs"), "game_shop");
            WritePrefab(Path.Combine(mod, "Prefabs", "POIs"), "mod_shop");
            File.WriteAllText(Path.Combine(mod, "ModInfo.xml"), "<xml><Name value='Big'/></xml>");
            File.WriteAllText(Path.Combine(mod, "rwg_group_big.xml"),
                "<prefabs><decoration name='game_shop' position='0,40,0'/><decoration name='mod_shop' position='20,40,0'/></prefabs>");
            string config = Path.Combine(game, "Data", "Config");
            Directory.CreateDirectory(config);
            File.WriteAllText(Path.Combine(config, "biomes.xml"), "<biomes/>");
            File.WriteAllText(Path.Combine(config, "rwgmixer.xml"), "<rwgmixer/>");
            var install = GameInstall.Open(game, Path.Combine(root, "user"));
            var file = Assert.Single(PoiGroupFile.Scan(install).Files);
            Assert.Empty(PoiGroupFile.Scan(install, PrefabSources.Game | PrefabSources.Local).Files);

            var library = PrefabLibrary.Load(install);
            Assert.Equal(0, new PoiGroup(file, library).MissingCount);
            var group = new PoiGroup(file, library.ForGenerator(PrefabSources.Game));
            Assert.Equal(["mod_shop"], group.MissingNames);
            Assert.True(group.HasTurnedOff);
        }
        finally { Directory.Delete(root, true); }
    }

    private static void WritePrefab(string folder, string name)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, name + ".xml"), "<prefab><property name='PrefabSize' value='10,10,10'/></prefab>");
        File.WriteAllBytes(Path.Combine(folder, name + ".tts"), []);
    }

    [Fact]
    public void Picture_layers_streets_first_and_turns_north_up()
    {
        var group = Group(new("shop", new(0, 40, 0), 1), new("rwg_tile_test", new(0, 36, 0), 0));
        var image = group.Picture(p =>
        {
            var pixels = new uint[p.Size.X * p.Size.Z];
            if (p.IsStreetTile) Array.Fill(pixels, 0xFF008000u);
            else pixels[0] = 0xFFFF0000u;
            return new(p.Size.X, p.Size.Z, pixels);
        }, 40);
        Assert.NotNull(image);
        Assert.Equal(40, image.Width);
        Assert.Equal(0xFFFF0000u, image.Pixels[39 * 40]);
        Assert.Equal(0xFF008000u, image.Pixels[0]);
    }

    [Fact]
    public void Distance_transform_matches_nearest_cell()
    {
        var marked = new[] { (X: 3, Z: 2), (X: 5, Z: 6), (X: 1, Z: 8), (X: 5, Z: 0) };
        var mask = new byte[9 * 10];
        foreach (var c in marked) mask[c.Z * 9 + c.X] = 1;
        var measured = SiteDistance.Measure(mask, 9, 10, 1);
        for (int z = 0; z < 10; z++)
            for (int x = 0; x < 9; x++)
                Assert.Equal(marked.Min(c => (c.X - x) * (c.X - x) + (c.Z - z) * (c.Z - z)), measured[z * 9 + x]);
    }

    private static PoiGroup Group(params PoiGroupPiece[] pieces) => new(new PoiGroupFile("rwg_group_test.xml", "Test", pieces), Library);

    private static PrefabInstance Add(World world, string name, int x, int z)
    {
        var p = new PrefabInstance { Name = name, Position = new(x, 40, z) };
        world.Prefabs.Add(p);
        return p;
    }

    private static HashSet<(int X, int Z)> Cells(PoiGroupLayout layout) =>
        layout.Runs.SelectMany(run => Enumerable.Range(run.X0, run.X1 - run.X0).Select(x => (x, run.Z))).ToHashSet();
}
