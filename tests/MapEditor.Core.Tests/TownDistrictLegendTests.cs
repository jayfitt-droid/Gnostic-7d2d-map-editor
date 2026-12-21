using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using DistrictColour = (byte R, byte G, byte B);

namespace MapEditor.Core.Tests;

public sealed class TownDistrictLegendTests
{
    private static readonly DistrictColour Red = (255, 0, 0);
    private static readonly DistrictColour Green = (0, 255, 0);
    private static readonly DistrictColour Blue = (0, 0, 255);
    private static readonly DistrictColour Cyan = (0, 255, 255);
    private static readonly DistrictColour Grey = (160, 160, 160);

    public static TheoryData<string[], string[], string[], string[]> DistrictRows => new()
    {
        // Rows group tiles by district name and keep the colour.
        {
            ["commercial", "downtown", "commercial"], ["red", "blue", "red"],
            ["Commercial", "Downtown"], ["red", "blue"]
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
        DistrictColour Colour(string name) => name switch { "red" => Red, "green" => Green, _ => Blue };
        var rows = TownDistrictLegend.Rows(districts.Zip(colours.Select(Colour)));

        Assert.Equal(expectedLabels.Zip(expectedColours.Select(Colour)), rows.Select(row => (row.Label, row.Colour)));
    }

    [Fact]
    public void Planned_rows_combine_colours_and_sum_the_counts_using_the_shortest_name()
    {
        var rows = TownDistrictLegend.Rows([("forest_rural", Cyan), ("rural", Cyan), ("forest_rural", Cyan),
            ("downtown", Red), ("rural", Blue)]);

        Assert.Equal([new("Rural", Cyan, 3), new("Downtown", Red, 1), new("Rural", Blue, 1)], rows);
        var counts = TownDistrictLegend.Counts(rows, rows);
        Assert.Equal(rows.Count, counts.Count);
        Assert.All(rows, row => Assert.Equal(row.Count, counts[row]));
        Assert.Empty(TownDistrictLegend.Counts([], rows));
    }

    [Fact]
    public void Equally_short_names_use_tile_count_then_ordinal_name()
    {
        var rows = TownDistrictLegend.Rows([("alfa", Red), ("zulu", Red), ("zulu", Red),
            ("zulu", Blue), ("alfa", Blue)]);

        Assert.Equal([new("Zulu", Red, 3), new("Alfa", Blue, 2)], rows);
    }

    [Fact]
    public void Planned_and_built_rows_merge_by_colour_and_keep_active_plan_counts()
    {
        (string Name, DistrictColour Colour)[] active = [("forest_rural", Cyan), ("forest_rural", Cyan)];
        var planned = active.Append(("desert_rural", Cyan));
        var built = TownDistrictLegend.BuiltTiles(WorldWithPrefabs("rwg_tile_rural_cap", "rwg_tile_downtown_cap"),
            PrefabLibrary.Of([]), Mixer());

        var displayed = TownDistrictLegend.MergeRows(planned, built);

        Assert.Equal([new("Rural", Cyan, 4), new("City core", Red, 1)], displayed);
        var count = Assert.Single(TownDistrictLegend.Counts(TownDistrictLegend.Rows(active), displayed));
        Assert.Equal("Rural", count.Key.Label);
        Assert.Equal(2, count.Value);
    }

    [Fact]
    public void Labels_capitalize_the_first_letter_and_replace_underscores()
    {
        var row = Assert.Single(TownDistrictLegend.Rows([("wasteland_commercial", Blue)]));

        Assert.Equal("Wasteland commercial", row.Label);
    }

    [Theory]
    [InlineData("countrytown", "Country town")]
    [InlineData("countryresidential", "Country residential")]
    [InlineData("oldwest", "Old west")]
    public void Labels_split_the_games_run_together_names(string district, string expected)
    {
        Assert.Equal(expected, Assert.Single(TownDistrictLegend.Rows([(district, Blue)])).Label);
    }

    [Fact]
    public void No_tiles_give_no_rows()
    {
        Assert.Empty(TownDistrictLegend.Rows([]));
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
        Assert.Equal([new("City core", Red, 3), new("Other", Grey, 2)], TownDistrictLegend.BuiltRows(tiles));
    }

    [Fact]
    public void Built_rows_combine_same_colour_districts_including_other()
    {
        var world = WorldWithPrefabs("rwg_tile_rural_cap", "rwg_tile_forest_cap", "rwg_tile_grey_cap", "rwg_tile_unknown_cap");
        var tiles = TownDistrictLegend.BuiltTiles(world, PrefabLibrary.Of([]), Mixer());

        Assert.Equal([new("Grey", Grey, 2), new("Rural", Cyan, 2)], TownDistrictLegend.BuiltRows(tiles));
    }

    [Fact]
    public void A_known_street_tile_is_other_when_the_mixer_is_missing()
    {
        var world = WorldWithPrefabs("rwg_tile_downtown_cap");
        var library = PrefabLibrary.Of([Info("rwg_tile_downtown_cap")]);
        var tiles = TownDistrictLegend.BuiltTiles(world, library, RwgMixer.Empty);

        Assert.Equal(new TownDistrictLegend.Row("Other", Grey, 1), Assert.Single(TownDistrictLegend.BuiltRows(tiles)));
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
            <district name="forest_market">
                <property name="prefab_name" value="forest" />
                <property name="preview_color" value="0,1,1" />
            </district>
            <district name="grey">
                <property name="preview_color" value="0.627451,0.627451,0.627451" />
            </district>
        </rwgmixer>
        """), 512);
}
