using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class TownDistrictLegendTests
{
    public static TheoryData<string[], string[], string[], string[]> DistrictRows => new()
    {
        // Rows group tiles by district name and keep the colour.
        {
            ["commercial", "downtown", "commercial"], ["red", "red", "red"],
            ["Commercial", "Downtown"], ["red", "red"]
        },
        // Rows sort by tile count then name.
        {
            ["downtown", "rural", "commercial", "rural"], ["red", "green", "blue", "green"],
            ["Rural", "Commercial", "Downtown"], ["green", "blue", "red"]
        },
    };

    [Theory]
    [MemberData(nameof(DistrictRows))]
    public void Rows_group_and_order_districts_with_their_colours(
        string[] districts, string[] colours, string[] expectedLabels, string[] expectedColours)
    {
        var rows = TownDistrictLegend.Rows<string>(districts.Zip(colours));

        Assert.Equal(expectedLabels.Zip(expectedColours), rows);
    }

    [Fact]
    public void Counts_are_keyed_by_the_row_labels()
    {
        var counts = TownDistrictLegend.Counts(["wasteland_commercial", "downtown", "downtown"]);
        Assert.Equal(2, counts.Count);
        Assert.Equal(2, counts["Downtown"]);
        Assert.Equal(1, counts["Wasteland commercial"]);
        Assert.Empty(TownDistrictLegend.Counts([]));
    }

    [Fact]
    public void Labels_capitalize_the_first_letter_and_replace_underscores()
    {
        var row = Assert.Single(TownDistrictLegend.Rows<string>([("wasteland_commercial", "blue")]));

        Assert.Equal("Wasteland commercial", row.Label);
    }

    [Fact]
    public void No_tiles_give_no_rows()
    {
        Assert.Empty(TownDistrictLegend.Rows<string>([]));
    }

    [Fact]
    public void Built_tile_uses_the_mixers_prefab_name_and_rotated_footprint()
    {
        var world = WorldWithPrefabs("RWG_TILE_DOWNTOWN_CAP");
        var prefab = Assert.Single(world.Prefabs);
        prefab.Position = new Int3(-250, 20, 50);
        prefab.Rotation = 1;
        var library = PrefabLibrary.Of([Info("rwg_tile_downtown_cap")]);
        var mixer = Mixer();

        var tile = Assert.Single(TownDistrictLegend.BuiltTiles(world, library, mixer));

        Assert.Same(prefab, tile.Prefab);
        Assert.Equal(new GridRect(6, 306, 156, 386), tile.Footprint);
        Assert.Equal("city_core", tile.DistrictName);
        Assert.Equal(((byte)255, (byte)0, (byte)0), tile.Colour);
    }

    [Fact]
    public void Built_tiles_prefer_the_base_district_when_an_alias_shares_its_prefabs()
    {
        var world = WorldWithPrefabs("rwg_tile_rural_cap");
        var library = PrefabLibrary.Of([Info("rwg_tile_rural_cap")]);

        var tile = Assert.Single(TownDistrictLegend.BuiltTiles(world, library, Mixer()));

        Assert.Equal("rural", tile.DistrictName);
        Assert.Equal(((byte)0, (byte)255, (byte)255), tile.Colour);
    }

    [Fact]
    public void Built_legend_counts_the_whole_world_and_groups_unknown_street_tiles_as_other()
    {
        var world = WorldWithPrefabs("rwg_tile_downtown_cap", "rwg_tile_downtown_cap", "rwg_tile_downtown_cap",
            "rwg_tile_mod_cap", "rwg_tile_unknown_cap", "house");
        world.Prefabs[1].Position = new Int3(200, 20, 200);
        var library = PrefabLibrary.Of([Info("rwg_tile_downtown_cap"), Info("rwg_tile_mod_cap"), Info("house")]);

        var tiles = TownDistrictLegend.BuiltTiles(world, library, Mixer());

        Assert.Equal(5, tiles.Count);
        Assert.Equal(new GridRect(256, 256, 406, 406), tiles[4].Footprint);
        Assert.Equal([("City core", ((byte)255, (byte)0, (byte)0)), ("Other", ((byte)160, (byte)160, (byte)160))],
            TownDistrictLegend.BuiltRows(tiles));
    }

    [Fact]
    public void A_known_street_tile_is_other_when_the_mixer_is_missing()
    {
        var world = WorldWithPrefabs("rwg_tile_downtown_cap");
        var library = PrefabLibrary.Of([Info("rwg_tile_downtown_cap")]);
        var tiles = TownDistrictLegend.BuiltTiles(world, library, RwgMixer.Empty);

        Assert.Equal(("Other", ((byte)160, (byte)160, (byte)160)), Assert.Single(TownDistrictLegend.BuiltRows(tiles)));
    }

    [Fact]
    public void A_street_tile_missing_from_the_library_takes_its_district_from_its_name()
    {
        var world = WorldWithPrefabs("rwg_tile_downtown_custom_t");

        var tile = Assert.Single(TownDistrictLegend.BuiltTiles(world, PrefabLibrary.Of([]), Mixer()));

        Assert.Equal("city_core", tile.DistrictName);
    }

    private static PrefabInfo Info(string name) => new(name, "", new Int3(80, 20, 150), 0, 0, 0, [], null);

    private static World WorldWithPrefabs(params string[] names)
    {
        var world = new World { Name = "Test", Size = 512, Height = new Grid<ushort>(512, 512) };
        world.Prefabs.AddRange(names.Select(name => new PrefabInstance { Name = name }));
        return world;
    }

    private static RwgMixer Mixer() => RwgMixer.Parse(XDocument.Parse("""
        <rwgmixer>
            <district name="city_core">
                <property name="prefab_name" value="downtown" />
                <property name="preview_color" value="1,0,0" />
            </district>
            <district name="forest_rural">
                <property name="prefab_name" value="rural" />
                <property name="preview_color" value="0,1,0" />
            </district>
            <district name="rural">
                <property name="preview_color" value="0,1,1" />
            </district>
        </rwgmixer>
        """), 512);
}
