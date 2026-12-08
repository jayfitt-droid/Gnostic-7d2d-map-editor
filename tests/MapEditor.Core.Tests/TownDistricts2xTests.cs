using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class TownDistricts2xTests
{
    private static XDocument MixerXml() => XDocument.Parse("""
        <rwgmixer>
          <township name="town"><property name="spawn_gateway" value="false"/></township>
          <district name="residential">
            <property name="spawn_weight" value="1"/>
            <property name="required_township" value="town"/>
          </district>
          <district name="wasteland_commercial">
            <property name="spawn_weight" value="1"/>
            <property name="required_township" value="town"/>
          </district>
        </rwgmixer>
        """);

    private static DistrictType District(string name, float weight = 1, params string[] avoided) =>
        new(name, name, [], weight, ["town"], avoided, false, default);

    [Fact]
    public void Mixer_parse_defaults_to_game_3_and_accepts_game_2()
    {
        Assert.Equal(3, RwgMixer.Empty.GameMajorVersion);
        Assert.Equal(3, RwgMixer.Parse(MixerXml(), 2048).GameMajorVersion);
        Assert.Equal(2, RwgMixer.Parse(MixerXml(), 2048, 2).GameMajorVersion);
    }

    [Fact]
    public void Downtown_goes_first_then_weight_and_outskirts_do_not_use_the_share()
    {
        var residential = District("residential", 1.1f);
        var commercial = District("commercial");
        var downtown = District("downtown", 0.8f);
        // Separate cells leave no swaps. Seed 7 visits the free cells in order 0, 30, 20, 10.
        TownTile[] tiles = [new(0, 0), new(10, 0), new(20, 0), new(30, 0), new(40, 0) { District = residential }];

        Assert.Empty(TownGenerator.AssignDistricts2x(tiles, [commercial, residential, downtown], 7));

        Assert.Equal(["downtown", "commercial", "residential", "residential", "residential"],
            tiles.Select(t => t.District?.Name));
    }

    [Fact]
    public void Equal_weights_keep_mixer_order()
    {
        var residential = District("residential");
        var commercial = District("commercial");
        TownTile[] tiles = [new(0, 0), new(10, 0), new(20, 0), new(30, 0)];
        var swappedOrder = tiles.Select(t => new TownTile(t.Cx, t.Cz)).ToArray();

        Assert.Empty(TownGenerator.AssignDistricts2x(tiles, [residential, commercial], 7));
        Assert.Empty(TownGenerator.AssignDistricts2x(swappedOrder, [commercial, residential], 7));

        Assert.Equal(["residential", "commercial", "commercial", "residential"], tiles.Select(t => t.District?.Name));
        Assert.Equal(["commercial", "residential", "residential", "commercial"], swappedOrder.Select(t => t.District?.Name));
    }

    [Fact]
    public void Avoidance_is_two_way_and_uses_only_sides_and_blocked_tiles_drop()
    {
        var downtown = District("downtown");
        var residential = District("residential", 1, "downtown", "rural");
        var diagonal = new TownTile(1, 1);
        var blocked = new TownTile(-1, 0);
        TownTile[] tiles =
        [
            new(0, 0) { District = residential }, new(-2, 0) { District = District("rural") }, diagonal, blocked,
        ];

        Assert.Equal([blocked], TownGenerator.AssignDistricts2x(tiles, [downtown, residential], 1));
        Assert.Same(downtown, diagonal.District);
        Assert.Null(blocked.District);
    }

    [Fact]
    public void Grouping_joins_split_patches_by_swapping_at_the_origin_and_keeps_the_counts()
    {
        var residential = District("residential");
        var commercial = District("commercial");
        TownTile[] tiles =
        [
            new(-2, 0) { District = District("residential") }, new(-1, 0) { District = residential },
            new(0, 0) { District = commercial }, new(1, 0) { District = residential },
            new(2, 0) { District = commercial },
        ];

        Assert.Empty(TownGenerator.AssignDistricts2x(tiles, [residential, commercial], 7));

        Assert.Equal(["residential", "residential", "residential", "commercial", "commercial"],
            tiles.Select(t => t.District?.Name));
    }

    [Fact]
    public void Grouping_never_swaps_with_downtown()
    {
        var residential = District("residential");
        var downtown = District("downtown");
        TownTile[] tiles =
        [
            new(-1, 0) { District = residential }, new(0, 0) { District = downtown }, new(1, 0) { District = residential },
        ];

        Assert.Empty(TownGenerator.AssignDistricts2x(tiles, [residential, downtown], 7));

        Assert.Equal(["residential", "downtown", "residential"], tiles.Select(t => t.District?.Name));
    }

    [Fact]
    public void Grouping_never_swaps_next_to_an_avoided_district()
    {
        var residential = District("residential", 1, "industrial");
        var commercial = District("commercial");
        TownTile[] tiles =
        [
            new(-1, 0) { District = residential }, new(0, 0) { District = commercial }, new(1, 0) { District = residential },
            new(0, 1) { District = District("industrial") },
        ];

        Assert.Empty(TownGenerator.AssignDistricts2x(tiles, [residential, commercial], 7));

        Assert.Equal(["residential", "commercial", "residential", "industrial"], tiles.Select(t => t.District?.Name));
    }

    [Fact]
    public void Layout_is_repeatable_and_uses_different_rules_for_each_version()
    {
        (int, int, string?)[] Layout(int version)
        {
            var mixer = RwgMixer.Parse(MixerXml(), 2048, version);
            // Keep the same set of eligible districts for both versions.
            mixer.Districts.Remove("wasteland_commercial");
            mixer.Districts.Add("commercial", District("commercial"));
            var township = mixer.Townships.Single();
            var plan = new TownPlan { Township = township };
            var cells = (from z in Enumerable.Range(0, 4) from x in Enumerable.Range(0, 4) select (x, z)).ToHashSet();
            TownGenerator.LayOut(plan, mixer, cells, township, 7, fixedCore: cells);
            return plan.Tiles.Select(t => (t.Cx, t.Cz, t.District?.Name)).ToArray();
        }

        var game2 = Layout(2);
        Assert.Equal(16, game2.Length);
        Assert.Equal(game2, Layout(2));
        Assert.False(game2.SequenceEqual(Layout(3)));
    }

    [Theory]
    [InlineData(2, 0, false)]
    [InlineData(2, 1, true)]
    [InlineData(2, 2, false)]
    [InlineData(3, 0, true)]
    public void Both_planners_use_the_centre_tile_biome_for_game_2_wasteland_districts(int version, byte centreBiome, bool expected)
    {
        var mixer = RwgMixer.Parse(MixerXml(), 600, version);
        var options = new TownOptions(mixer.Townships.Single(), 7);
        var indices = new Grid<byte>(4, 4);
        indices[1, 1] = centreBiome;
        indices[2, 2] = 1;
        var world = new World
        {
            Name = "Test", Size = 600, Height = new Grid<ushort>(600, 600),
            Biomes = new IndexedLayer(indices, [BiomeLayout.ForestColor, BiomeLayout.WastelandColor, 0x000001]),
        };
        Array.Fill(world.Height.Data, World.MetresToHeight(40));
        var cells = new HashSet<(int, int)> { (1, 1), (1, 2), (2, 1), (2, 2) };
        var drawn = TownGenerator.Plan(world, PrefabLibrary.Empty, mixer, BiomeTable.Vanilla,
            new GridRect(150, 150, 450, 450), options);
        var staged = TownGenerator.PlanCells(world, PrefabLibrary.Empty, mixer, BiomeTable.Vanilla, cells, cells, options);

        foreach (var plan in new[] { drawn, staged })
        {
            Assert.Equal(4, plan.Tiles.Count);
            Assert.Equal(expected, plan.Tiles.Any(t => t.District?.Name == "wasteland_commercial"));
        }
    }
}
