using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class SavedPoiGroupTests : IDisposable
{
    private static readonly PrefabInfo Shop = new("shop", "", new(6, 10, 6), -3, 0, 0, [], null);
    private static readonly PrefabInfo Tile = Shop with { Name = "rwg_tile_test", Size = new(20, 10, 20), YOffset = -5 };
    private static readonly PrefabInfo Part = Shop with { Name = "part", Size = new(2, 2, 2), YOffset = 2, Tags = ["part"] };
    private static readonly PrefabLibrary Library = PrefabLibrary.Of([Shop, Tile, Part]);
    private readonly DirectoryInfo _scratch = Directory.CreateTempSubdirectory("mapeditor-saved-groups-");
    private string Folder => Path.Combine(_scratch.FullName, "Groups");
    private SavedPoiGroups Store => new(Folder);
    private static PoiGroupPiece[] Pieces => [new(Shop.Name, new(0, 38, 0), 0), new(Shop.Name, new(24, 38, 0), 0)];

    [Fact]
    public void Uneven_source_ground_and_unresolved_box_y_round_trip_at_the_new_site()
    {
        var world = TestWorlds.Flat(256, 40);
        for (int z = 0; z < world.Size; z++)
            world.Height.Row(z)[128..].Fill(World.MetresToHeight(60));
        var right = Add(world, Shop, 20, 70, 14, rotation: 5);
        right.GroundLevel = true;
        var left = Add(world, Shop, -30, 43, -14);

        var capture = PoiGroupCapture.Capture(world, Library, [left, right], [], _ => false);
        Assert.Null(capture.Refusal);
        Assert.Equal(40, capture.Ground);
        Assert.Equal([new(Shop.Name, new(50, 47, 28), 1), new(Shop.Name, new(0, 43, 0), 0)], capture.Pieces);
        Assert.Equal(70, right.Position.Y);
        Assert.True(right.NeedsGroundLevelOffset);

        string path = Store.Save("McDonald", capture.Pieces, capture.Ground);
        var document = XDocument.Load(path);
        Assert.All(document.Root!.Elements(), element =>
        {
            Assert.Equal("model", (string?)element.Attribute("type"));
            Assert.Null(element.Attribute("y_is_groundlevel"));
        });
        var read = PoiGroupFile.Read(path);
        Assert.Equal(capture.Pieces, read.Pieces);
        var group = new PoiGroup(read, Library);
        Assert.Equal(40, group.Ground);
        Assert.Equal("McDonald", Assert.Single(Store.Scan().Files).Name);

        var target = TestWorlds.Flat(256, 75);
        var undo = new UndoStack();
        PoiGroupPlacement? result = null;
        Assert.True(new EditRunner(undo).Run(target, "Place group",
            s => result = new PoiGroupPlacer(target, Library).Place(group, 128, 128, 0, s)));
        Assert.Equal([82, 78], result!.Placed.Select(p => p.Position.Y));
        Assert.Equal(75, result.Ground);
        Assert.True(undo.CanUndo);
    }

    [Fact]
    public void Tiles_level_with_each_other_and_riders_follow_their_tile()
    {
        var world = TestWorlds.Flat(256, 40);
        var far = Add(world, Tile, 30, 56, 0);
        var rider = Add(world, Shop, 33, 61, 3);
        var near = Add(world, Tile, -30, 36, 0);
        var capture = PoiGroupCapture.Capture(world, Library, [near, far], [], _ => false);

        Assert.Equal(40, capture.Ground);
        Assert.Equal([Tile.Name, Shop.Name, Tile.Name], capture.Pieces.Select(p => p.Name));
        Assert.Equal([36, 41, 36], capture.Pieces.Select(p => p.Position.Y));
    }

    [Fact]
    public void Placed_group_expands_and_shifts_as_one_with_its_riders()
    {
        var world = TestWorlds.Flat(256, 40);
        var identity = new PlacedPoiGroup(Guid.NewGuid(), "Airport", 55, []);
        var first = Add(world, Shop, 10, 53, 10);
        var part = Add(world, Part, 11, 62, 11);
        var second = Add(world, Shop, 20, 58, 30);
        first.Group = second.Group = identity;
        var loose = Add(world, Shop, -50, 44, -12);
        var street = Add(world, Tile, -50, 36, 30);

        var capture = PoiGroupCapture.Capture(world, Library, [loose, second, street], [], _ => false);

        Assert.Equal(40, capture.Ground);
        Assert.Equal([38, 47, 43, 44, 36], capture.Pieces.Select(p => p.Position.Y));
        Assert.Equal(5, world.Prefabs.Count);
        Assert.Same(identity, first.Group);
    }

    [Fact]
    public void Exclusions_count_unknown_pieces_bridges_their_riders_and_spawns()
    {
        var world = TestWorlds.Flat(256);
        var bridge = Add(world, Tile, -30, 36, 0);
        _ = Add(world, Shop, -29, 38, 1);
        var unknown = Add(world, Shop with { Name = "missing" }, 20, 38, 0);
        var remaining = Add(world, Shop, 40, 38, 0);
        var spawn = new SpawnPoint();
        world.Spawns.Add(spawn);
        var capture = PoiGroupCapture.Capture(world, Library, [bridge, unknown, remaining], [spawn], p => p == bridge);

        Assert.NotNull(capture.Refusal);
        Assert.Equal((1, 1, 1, 1), (capture.Bridges, capture.Unknown, capture.Riders, capture.Spawns));
        Assert.Throws<InvalidDataException>(() => Store.Save("Too small", capture.Pieces, capture.Ground));
        Assert.False(Directory.Exists(Folder));

        var another = Add(world, Shop, 55, 38, 0);
        capture = PoiGroupCapture.Capture(world, Library, [bridge, unknown, remaining, another], [spawn], p => p == bridge);
        Assert.Null(capture.Refusal);
        Assert.Equal([0, 15], capture.Pieces.Select(p => p.Position.X));
    }

    [Theory]
    [InlineData("")]
    [InlineData("CON")]
    [InlineData("lpt1.txt")]
    [InlineData("bad/name")]
    [InlineData("bad\\name")]
    [InlineData("a:b")]
    [InlineData("name.")]
    [InlineData("name ")]
    public void Invalid_names_are_rejected(string name)
    {
        Assert.NotNull(SavedPoiGroups.NameError(name));
        Assert.Throws<ArgumentException>(() => Store.Save(name, Pieces));
        Assert.False(Directory.Exists(Folder));
    }

    [Fact]
    public void Saves_and_renames_never_replace_and_a_case_only_rename_works()
    {
        Assert.NotNull(SavedPoiGroups.NameError(new string('A', 256)));
        string first = Store.Save("McDonald", Pieces);
        string other = Store.Save("Other", Pieces);
        Assert.Throws<IOException>(() => Store.Save("mcdonald", Pieces));
        Assert.Throws<IOException>(() => Store.Rename(first, "OTHER"));
        Assert.Throws<InvalidDataException>(() => Store.Rename(Path.Combine(_scratch.FullName, "outside.xml"), "New"));
        Assert.Throws<InvalidDataException>(() => Store.ExistingFile(Path.Combine(Folder, "inner", "group.xml")));
        Assert.Throws<FileNotFoundException>(() => Store.ExistingFile(Path.Combine(Folder, "missing.xml")));

        string renamed = Store.Rename(first, "McDONALD");
        Assert.Equal("rwg_group_McDONALD.xml", Path.GetFileName(renamed));
        Assert.Equal("McDONALD", Store.Scan().Files.Single(f => f.Path != other).Name);
        Assert.Equal(renamed, Store.ExistingFile(renamed.ToUpperInvariant()));

        Assert.Throws<ArgumentException>(() => Store.Save("Invalid XML", [Pieces[0] with { Name = "\0" }, Pieces[1]]));
        Assert.Equal(2, Directory.GetFiles(Folder).Length);
    }

    [Fact]
    public void Scan_handles_missing_bad_and_nested_files_without_creating_the_folder()
    {
        Assert.Equal((0, 0), (Store.Scan().Files.Count, Store.Scan().Skipped));
        Assert.False(Directory.Exists(Folder));
        Store.Save("One", Pieces);
        File.WriteAllText(Path.Combine(Folder, "bad.XML"), "<prefabs");
        File.WriteAllText(Path.Combine(Folder, "empty.xml"), "<prefabs />");
        string nested = Directory.CreateDirectory(Path.Combine(Folder, "Nested")).FullName;
        File.Copy(Path.Combine(Folder, "rwg_group_One.xml"), Path.Combine(nested, "nested.xml"));
        var scan = Store.Scan();
        Assert.Equal(2, scan.Skipped);
        Assert.Equal("One", Assert.Single(scan.Files).Name);
    }

    [Fact]
    public void Combined_scan_keeps_saved_groups_when_mod_prefabs_are_off()
    {
        string game = Path.Combine(_scratch.FullName, "game");
        string user = Path.Combine(_scratch.FullName, "user");
        string config = Directory.CreateDirectory(Path.Combine(game, "Data", "Config")).FullName;
        File.WriteAllText(Path.Combine(config, "biomes.xml"), "<biomes/>");
        File.WriteAllText(Path.Combine(config, "rwgmixer.xml"), "<rwgmixer/>");
        string mod = Directory.CreateDirectory(Path.Combine(game, "Mods", "Test")).FullName;
        File.WriteAllText(Path.Combine(mod, "ModInfo.xml"), "<xml/>");
        File.Copy(Store.Save("McDonald", Pieces), Path.Combine(mod, "rwg_group_mod.xml"));
        var install = GameInstall.Open(game, user);

        Assert.Equal(["Mod", "McDonald"], Store.ScanInstalled(install).Files.Select(f => f.Name));
        var saved = Assert.Single(Store.ScanInstalled(install, PrefabSources.Game).Files);
        Assert.Equal(("McDonald", SavedPoiGroups.Source, true), (saved.Name, saved.Mod, saved.IsSaved));
    }

    [Fact]
    public void Import_keeps_bytes_reuses_matches_suffixes_collisions_and_selects_listed_files()
    {
        string source = Path.Combine(_scratch.FullName, "rwg_group_traderBob.xml");
        const string xml = "<prefabs>\n <decoration name='shop' position='0,38,0'/>\n</prefabs>";
        File.WriteAllText(source, xml);
        Assert.Equal(source, Store.Import(source, [source]));
        Assert.False(Directory.Exists(Folder));

        string first = Store.Import(source, []);
        Assert.Equal("rwg_group_Trader Bob.xml", Path.GetFileName(first));
        Assert.Equal(File.ReadAllBytes(source), File.ReadAllBytes(first));
        Assert.Equal(first, Store.Import(source, []));
        Assert.Equal(first, Store.Import(first, []));

        File.WriteAllText(source, xml + "\n");
        string second = Store.Import(source, []);
        Assert.Equal("rwg_group_Trader Bob (2).xml", Path.GetFileName(second));
        Assert.Equal(File.ReadAllBytes(source), File.ReadAllBytes(second));
        Assert.Equal(second, Store.Import(source, []));
        File.WriteAllText(source, xml + "\n\n");
        Assert.Equal("rwg_group_Trader Bob (3).xml", Path.GetFileName(Store.Import(source, [])));
        File.WriteAllText(source, "<prefabs />");
        Assert.Throws<InvalidDataException>(() => Store.Import(source, []));
    }

    [Fact]
    public void Import_keeps_the_exact_name_of_a_group_saved_by_the_editor()
    {
        string shared = new SavedPoiGroups(Path.Combine(_scratch.FullName, "Friend")).Save("my_McDonald", Pieces, 40);
        Assert.Equal("rwg_group_my_McDonald.xml", Path.GetFileName(Store.Import(shared, [])));
        Assert.Equal("my_McDonald", Assert.Single(Store.Scan().Files).Name);
    }

    [Theory]
    [InlineData("mall_snow", "snow")]
    [InlineData("SnowMall", "snow")]
    [InlineData("Burnt_Forest", "burntforest")]
    public void Town_sites_reads_the_biome_in_a_saved_name(string name, string biome)
    {
        Store.Save(name, Pieces, 40);
        var group = new PoiGroup(Assert.Single(Store.Scan().Files), Library);
        Assert.Equal([biome], GroupBiomes.Of(group, RwgMixer.Empty).Tags);
    }

    [Fact]
    public void Town_requests_keep_their_counts_and_exact_labels_after_rename_or_delete()
    {
        string path = Store.Save("McDonald", Pieces);
        var file = Assert.Single(Store.Scan().Files);
        var request = new PoiGroupRequest(file.Key, "", file.Mod, 3);
        request = Assert.Single(PoiGroupRequest.Normalize([request]));
        Assert.Equal("McDonald", request.Name);
        Assert.Equal((request, 0), Assert.Single(PoiGroupRequest.Rows([request], [file])));

        string renamed = Store.Rename(path, "NewName");
        var mod = new PoiGroupFile(path, "A mod", Pieces);
        var rows = PoiGroupRequest.Rows([request], [.. Store.Scan().Files, mod]);
        Assert.Contains((request, -1), rows);
        Assert.Equal(0, rows[0].Request.Count);
        Assert.Equal(0, rows[1].Request.Count);
        Assert.Equal(-1, PoiGroupRequest.Find(mod.Key, [file.Key]));
        File.Delete(renamed);
        Assert.Equal((request, -1), Assert.Single(PoiGroupRequest.Rows([request], Store.Scan().Files)));
    }

    [Fact]
    public void Town_takedown_keeps_the_name_of_a_placed_saved_group()
    {
        var world = TestWorlds.Flat(256);
        const string key = "rwg_group_McDonald|Saved groups";
        var prefab = Add(world, Shop, 0, 38, 0);
        prefab.Group = new(Guid.NewGuid(), "McDonald", 40, []) { Stage = new(key, 0) };
        var settings = new GeneratorSettings();

        Assert.True(new EditRunner(new UndoStack()).Run(world, "Take down",
            s => Assert.Equal(1, TownOutput.ForgetGroups(world, Library, settings, s))));
        var site = Assert.Single(settings.GroupSites);
        Assert.Equal("McDonald", site.Name);
        Assert.Equal("McDonald", Assert.Single(GroupSite.Normalize([site with { Name = "" }], world.Size)).Name);
    }

    private static PrefabInstance Add(World world, PrefabInfo info, int x, int y, int z, int rotation = 0)
    {
        var prefab = new PrefabInstance { Name = info.Name, Position = new(x, y, z), Rotation = rotation };
        world.Prefabs.Add(prefab);
        return prefab;
    }

    public void Dispose() => _scratch.Delete(recursive: true);
}
