using System.Text;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class TileStreetsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mapeditor-tiles-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private const int Dirt = 1, Asphalt = 2, Gravel = 3;

    /// <summary>A flat 150 m street tile; <paramref name="block"/> gives the ground at (x, z), z counted from the south.</summary>
    private PrefabInfo Tile(string name, Func<int, int, int> block, int rotation = 0)
    {
        using (var w = new BinaryWriter(File.Create(Path.Combine(_dir, name + ".tts"))))
        {
            w.Write("tts\0"u8);
            w.Write(19u);
            w.Write((short)150);
            w.Write((short)1);
            w.Write((short)150);
            for (int z = 0; z < 150; z++)
                for (int x = 0; x < 150; x++)
                    w.Write((uint)block(x, z));
        }
        using (var w = new BinaryWriter(File.Create(Path.Combine(_dir, name + ".blocks.nim")), Encoding.UTF8))
        {
            w.Write(1);
            w.Write(3);
            foreach (var (id, blockName) in new[] { (Dirt, "terrDirt"), (Asphalt, "terrAsphalt"), (Gravel, "terrGravel") })
            {
                w.Write(id);
                w.Write(blockName);
            }
        }
        return Unread(name, rotation);
    }

    /// <summary>A street tile with no block files.</summary>
    private PrefabInfo Unread(string name, int rotation = 0) =>
        new(name, _dir, new Int3(150, 1, 150), 0, rotation, 0, ["streettile"], null);

    /// <summary>Streets 8 m wide to all four edges, the north-south one moved east by <paramref name="off"/>.</summary>
    private static Func<int, int, int> Cross(int off) =>
        (x, z) => x - off is >= 71 and < 79 || z is >= 71 and < 79 ? Asphalt : Dirt;

    private static int Shape(string name) => Array.IndexOf(TownGenerator.ShapeNames, name);

    [Fact]
    public void A_street_off_the_middle_is_measured_at_each_edge()
    {
        Assert.Equal([0f, 0f, 0f, 0f], TileStreets.Offsets(Tile("centred", Cross(0))));
        Assert.Equal([11f, 0f, 11f, 0f], TileStreets.Offsets(Tile("east", Cross(11))));
        Assert.Equal([39f, 0f, 39f, 0f], TileStreets.Offsets(Tile("west", Cross(-39))));
        Assert.True(TileStreets.OffCentre(Tile("off", Cross(11)), Shape("intersection")));
        // A metre or two is no more than the game's own tiles have.
        Assert.False(TileStreets.OffCentre(Tile("near", Cross(2)), Shape("intersection")));
    }

    [Fact]
    public void Only_the_edges_the_shape_opens_count()
    {
        // The stray street leaves east, which a straight tile doesn't open and a T does.
        var tile = Tile("stray", (x, z) => x is >= 71 and < 79 || x > 75 && z is >= 20 and < 28 ? Asphalt : Dirt);
        Assert.False(TileStreets.OffCentre(tile, Shape("straight")));
        Assert.True(TileStreets.OffCentre(tile, Shape("t")));

        // Stored turned: the open edges of a straight tile are the stored east and west ones.
        var turned = Tile("turned", (x, z) => z is >= 91 and < 99 ? Asphalt : Dirt, rotation: 1);
        Assert.True(TileStreets.OffCentre(turned, Shape("straight")));

        // A cap opens south. Stored with its street to the north, it is turned half round.
        var cap = Tile("cap", (x, z) => z > 75 && x is >= 91 and < 99 ? Asphalt : Dirt, rotation: 2);
        Assert.Equal([null, null, 20f, null], TileStreets.Offsets(cap));
        Assert.True(TileStreets.OffCentre(cap, Shape("cap")));

        // A quarter turn, with the street stored to the east: the other way round, it would end up north.
        var quarter = Tile("quarter", (x, z) => x > 75 && z is >= 91 and < 99 ? Asphalt : Dirt, rotation: 1);
        Assert.Equal([null, null, 20f, null], TileStreets.Offsets(quarter));
    }

    [Fact]
    public void Car_parks_verges_and_tracks_do_not_move_a_street()
    {
        // A car park joined to the street on one side, and another apart from it.
        Assert.Equal(0f, TileStreets.Offsets(Tile("carpark", (x, _) => x is >= 71 and < 140 or >= 5 and < 60 ? Asphalt : Dirt))[0]);
        // A gravel track with a strip of grass between the wheels, beside a car park.
        Assert.Equal(0f, TileStreets.Offsets(Tile("track", (x, _) => x is >= 71 and < 74 or >= 76 and < 79 ? Gravel : x < 40 ? Asphalt : Dirt))[0]);
        // A gravel street in the middle that touches a paved lot.
        Assert.Equal(0f, TileStreets.Offsets(Tile("lot", (x, _) => x is >= 71 and < 79 ? Gravel : x is >= 79 and < 120 ? Asphalt : Dirt))[0]);
        // A gravel shoulder that only just crosses the middle.
        Assert.Equal(11f, TileStreets.Offsets(Tile("shoulder", (x, _) => x is >= 60 and < 68 ? Asphalt : x is >= 68 and < 76 ? Gravel : Dirt))[0]);
        // Two carriageways with a strip between them; off the middle, they are still off.
        Assert.Equal(0f, TileStreets.Offsets(Tile("median", (x, _) => x is >= 65 and < 73 or >= 77 and < 85 ? Asphalt : Dirt))[0]);
        Assert.Equal(16f, TileStreets.Offsets(Tile("median_off", (x, _) => x is >= 87 and < 95 or >= 99 and < 107 ? Asphalt : Dirt))[0]);
        // A gravel verge that reaches the middle doesn't make an off-centre street a centred one.
        Assert.Equal(11f, TileStreets.Offsets(Tile("verge", (x, _) => x is >= 60 and < 68 ? Asphalt : x is >= 68 and < 135 ? Gravel : Dirt))[0]);
    }

    [Fact]
    public void A_tile_that_cannot_be_read_or_shows_no_street_is_not_off_centre()
    {
        Assert.False(TileStreets.OffCentre(Unread("missing"), Shape("intersection")));
        Assert.False(TileStreets.OffCentre(Tile("bare", (_, _) => Dirt), Shape("intersection")));
        File.WriteAllText(Path.Combine(_dir, "broken.tts"), "tts");
        File.WriteAllText(Path.Combine(_dir, "broken.blocks.nim"), "");
        Assert.False(TileStreets.OffCentre(Unread("broken"), Shape("intersection")));
    }

    /// <summary>Writes a street tile and its sidecar, and loads the folder as the game data is loaded.</summary>
    private PrefabLibrary Load(Func<int, int, int> block, int rotation = 0)
    {
        Tile("rwg_tile_edited", block);
        File.WriteAllText(Path.Combine(_dir, "rwg_tile_edited.xml"), $"""
            <prefab>
              <property name="PrefabSize" value="150, 1, 150" />
              <property name="RotationToFaceNorth" value="{rotation}" />
              <property name="Tags" value="streettile" />
            </prefab>
            """);
        return PrefabLibrary.Load([_dir]);
    }

    private static IReadOnlyList<float?> Offsets(PrefabLibrary library) => TileStreets.Offsets(library.Find("rwg_tile_edited")!);

    [Fact]
    public void An_edited_tile_has_its_new_streets_when_the_game_data_is_loaded_again()
    {
        Assert.Equal([11f, 0f, 11f, 0f], Offsets(Load(Cross(11))));

        var after = Load(Cross(0)).ForGenerator(PrefabSources.Game);
        Assert.Equal([0f, 0f, 0f, 0f], Offsets(after));
        Assert.False(TileStreets.OffCentre(after.Find("rwg_tile_edited")!, Shape("intersection")));

        // Only the sidecar changes: the tile is turned.
        Assert.Equal([11f, 0f, 11f, 0f], Offsets(Load(Cross(11))));
        Assert.Equal([0f, 11f, 0f, 11f], Offsets(Load(Cross(11), rotation: 1)));
    }

    [Fact]
    public void Streets_are_read_once_for_each_load_of_the_game_data()
    {
        var library = Load(Cross(11));
        var first = Offsets(library);

        Assert.Same(first, Offsets(library));
        Assert.Same(first, Offsets(library.ForGenerator(PrefabSources.Game)));
    }

    private static readonly RwgMixer Mixer = RwgMixer.Parse(System.Xml.Linq.XDocument.Parse("""
        <rwgmixer>
          <world><property name="world_size" value="0,99999"/><property class="town"><property name="tiles" value="1,40"/></property></world>
          <township name="town"/>
          <district name="downtown"><property name="spawn_weight" value="1"/><property name="required_township" value="town"/></district>
          <district name="gateway"><property name="spawn_weight" value="0"/></district>
        </rwgmixer>
        """), 2048);

    private static TownPlan Plan(IEnumerable<PrefabInfo> tiles, int seed = 1)
    {
        var world = TestWorlds.Flat(1500);
        return TownGenerator.Plan(world, PrefabLibrary.Of(tiles), Mixer, BiomeTable.Vanilla, new GridRect(150, 150, 1050, 1050),
            new TownOptions(Mixer.Townships.First(t => t.Name == "town"), seed) { NoOutskirts = true, Traders = 0, ConnectRoads = false });
    }

    private IEnumerable<PrefabInfo> Tiles(string suffix, Func<string, PrefabInfo> make) =>
        from district in new[] { "downtown", "gateway" }
        from shape in TownGenerator.ShapeNames
        select make($"rwg_tile_{district}_{shape}{suffix}");

    [Fact]
    public void A_town_leaves_out_off_centre_tiles()
    {
        var centred = Tiles("", n => Tile(n, Cross(0))).ToList();
        var off = Tiles("_mod", n => Tile(n, Cross(11))).ToList();
        for (int seed = 1; seed <= 5; seed++)
        {
            var plan = Plan(centred.Concat(off), seed);
            Assert.NotEmpty(plan.Tiles);
            Assert.All(plan.Tiles, t => Assert.DoesNotContain("_mod", t.Prefab!.Name));
            Assert.DoesNotContain(plan.Warnings, w => w.Contains("rwg_tile_"));
        }
    }

    [Fact]
    public void Tiles_that_can_be_read_are_chosen_as_unread_ones_are()
    {
        // Unread tiles always stay in, so they give the choice made without the check.
        var read = Tiles("", n => Tile(n, Cross(0))).Concat(Tiles("_02", n => Tile(n, Cross(0)))).ToList();
        var unread = Tiles("", n => Unread(n)).Concat(Tiles("_02", n => Unread(n)))
            .Select(t => t with { Folder = Path.Combine(_dir, "none") }).ToList();
        for (int seed = 1; seed <= 5; seed++)
            Assert.Equal(Plan(unread, seed).Tiles.Select(t => (t.Cx, t.Cz, t.Prefab!.Name)), Plan(read, seed).Tiles.Select(t => (t.Cx, t.Cz, t.Prefab!.Name)));
    }

    [Fact]
    public void With_only_off_centre_tiles_the_plain_tile_is_used_or_the_cell_stays_empty_with_the_reason()
    {
        var off = Tiles("", n => Tile(n, Cross(11))).ToList();
        var plain = TownGenerator.ShapeNames.Select(s => Tile("rwg_tile_" + s, Cross(0))).ToList();
        Assert.All(Plan(off.Concat(plain)).Tiles, t => Assert.Contains(plain, p => p.Name == t.Prefab!.Name));

        var empty = Plan(off);
        Assert.NotEmpty(empty.Tiles);
        Assert.All(empty.Tiles, t => Assert.Null(t.Prefab));
        Assert.Contains(empty.Warnings, w => w.Contains("don't meet the middle of the tile edge"));
        Assert.DoesNotContain(empty.Warnings, w => w.StartsWith("no rwg_tile_"));
        Assert.Equal(empty.Warnings.Distinct(), empty.Warnings);

        Assert.Contains(Plan([]).Warnings, w => w.StartsWith("no rwg_tile_"));
    }
}
