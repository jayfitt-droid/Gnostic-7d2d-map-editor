using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Outskirts;

namespace MapEditor.Core.Tests;

/// <summary>Single POIs that stay beside a new town (#1082).</summary>
public sealed class PoisBesideTownTests
{
    private const int Size = 900;
    private const float Before = 40;
    private const string TileName = "rwg_tile_downtown_cap";

    private static readonly RwgMixer Mixer = RwgMixer.Parse(XDocument.Parse("<rwgmixer><township name=\"town\"/></rwgmixer>"), Size);
    private static readonly PrefabInfo Shop = new("shop", "POIs", new Int3(30, 12, 24), -1, 0, 0, [], null);
    private static readonly PrefabInfo StreetTile = new(TileName, "RWGTiles", new Int3(150, 22, 150), -12, 0, 0, ["streettile"], null);
    private static readonly PrefabLibrary Library = PrefabLibrary.Of(
        [Shop, StreetTile, Shop with { Name = "gas_station" }, Shop with { Name = "part_crate", Tags = ["part"] }, Shop with { Name = "rwg_bridge_tile_01" }]);

    /// <summary>The town's three tiles cover x from 300 to 450 and z from 150 to 600, so its slope is 110 m wide.</summary>
    private static readonly TownTile[] Tiles = [new(2, 1), new(2, 2), new(2, 3)];
    private const int TownEdge = 450;

    private readonly World _world = TestWorlds.Flat(Size, Before, roads: true);
    private readonly UndoStack _undo = new();
    private readonly EditRunner _edits;

    public PoisBesideTownTests()
    {
        _edits = new EditRunner(_undo);
        _edits.Failed += (_, e) => throw new InvalidOperationException("The edit failed.", e.Error);
    }

    private PrefabInstance At(string name, int x, int z, int ground = (int)Before) => new()
    {
        Name = name, Position = new(_world.GridToWorld(x), PrefabPlacer.PrefabY(Library.Find(name)!, ground), _world.GridToWorld(z)),
    };

    private PrefabInstance Add(string name, int x, int z, int ground = (int)Before)
    {
        var prefab = At(name, x, z, ground);
        _world.Prefabs.Add(prefab);
        return prefab;
    }

    private GridRect Footprint(PrefabInstance p) => PrefabPlacer.Footprint(_world, p, Library);

    private TownPlan Plan(int ground, params TownTile[] tiles)
    {
        var plan = new TownPlan { Township = Mixer.Townships.First(t => t.Name == "town"), Ground = ground };
        foreach (var t in tiles.Length == 0 ? Tiles : tiles)
        {
            plan.Tiles.Add(new TownTile(t.Cx, t.Cz, t.OriginX, t.OriginZ));
            plan.Prefabs.Add(At(TileName, t.X0, t.Z0, ground));
        }
        return plan;
    }

    private void Build(TownPlan plan) =>
        Assert.True(_edits.Run(_world, "Town", s => DrawnTown.Build(_world, Library, plan, plan.Bounds, new GeneratorSettings(), null, s)));

    private ushort[] Heights() => [.. _world.Height.Data];

    private static void AssertSameIn(GridRect area, ushort[] expected, World world)
    {
        for (int z = area.Z0; z < area.Z1; z++)
            for (int x = area.X0; x < area.X1; x++)
                Assert.True(expected[x + z * world.Size] == world.Height[x, z], $"The ground changed at {x}, {z}.");
    }

    private static void AssertLevel(World world, GridRect tile, int ground)
    {
        for (int z = tile.Z0; z < tile.Z1; z++)
            Assert.True(world.Height.Row(z)[tile.X0..tile.X1].IndexOfAnyExcept(World.MetresToHeight(ground)) < 0, $"Row {z} of a tile isn't level.");
    }

    [Theory]
    [InlineData(55, 30, false)]
    [InlineData(25, 30, false)]
    [InlineData(60, 70, false)]
    [InlineData(55, 30, true)]
    [InlineData(20, 5, true)]
    public void A_poi_beside_a_drawn_town_keeps_its_ground_and_the_slope_ends_at_it(int town, int gap, bool uneven)
    {
        Build(Plan(town));
        var without = Heights();
        _undo.Undo();
        var cells = Footprint(Add("shop", TownEdge + gap, 360));
        // Placed with Flatten off.
        if (uneven)
            for (int z = cells.Z0; z < cells.Z1; z++)
                for (int x = cells.X0; x < cells.X1; x++) _world.Height[x, z] = World.MetresToHeight(Before + MathF.Sin(x) + MathF.Cos(z));
        var before = Heights();

        Build(Plan(town));

        AssertSameIn(cells, before, _world);
        foreach (var t in Tiles) AssertLevel(_world, t.Cells, town);
        if (gap >= 30)
        {
            int up = Math.Sign(town - Before);
            for (int z = cells.Z0; z < cells.Z1; z++)
                for (int x = TownEdge; x < cells.X0 - (uneven ? 1 : 0); x++)
                {
                    float step = up * (World.HeightToMetres(_world.Height[x - 1, z]) - World.HeightToMetres(_world.Height[x, z]));
                    Assert.True(step is >= 0 and < 1.001f, $"A step of {step} m at {x}, {z}");
                }
        }
        // On the side with no POI the slope is as ever.
        AssertSameIn(new(0, 0, TownEdge, Size), without, _world);
        var built = Heights();

        _undo.Undo();
        Assert.Equal(before, _world.Height.Data);
        _undo.Redo();
        Assert.Equal(built, _world.Height.Data);

        // Another town where the first was deleted by hand.
        Assert.True(_edits.Run(_world, "Delete", s =>
        {
            s.TouchList(_world.Prefabs, p => p.Clone(), GridRect.Empty);
            _world.Prefabs.RemoveAll(p => p.Name == TileName);
        }));
        Build(Plan(town));
        AssertSameIn(cells, before, _world);
        foreach (var t in Tiles) AssertLevel(_world, t.Cells, town);
        while (_undo.CanUndo) _undo.Undo();
        Assert.Equal(before, _world.Height.Data);
    }

    [Theory]
    [InlineData("shop")]
    [InlineData("rwg_bridge_tile_01")]
    [InlineData("part_crate")]
    public void What_has_no_ground_of_its_own_changes_nothing_in_the_slope(string name)
    {
        // An old street tile stays at the edge of the slope. A shop on it has the tile's ground.
        Add(TileName, 500, 300);
        Build(Plan(60));
        var without = Heights();
        _undo.Undo();
        Add(name, name == "shop" ? 520 : 460, name == "shop" ? 320 : 500);

        Build(Plan(60));

        Assert.Equal(without, _world.Height.Data);
    }

    [Fact]
    public void A_member_of_a_placed_group_is_spared_with_the_groups_site_as_before()
    {
        Build(Plan(60));
        var without = Heights();
        _undo.Undo();
        var before = Heights();
        var member = Add("shop", 480, 360);
        member.Group = new PlacedPoiGroup(Guid.NewGuid(), "Mall", (int)Before, []);
        var cells = Footprint(member);
        var eased = new GridRect(cells.X0 - 6, cells.Z0 - 6, cells.X1 + 6, cells.Z1 + 6);

        Build(Plan(60));

        AssertSameIn(cells, before, _world);
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                if (!eased.Contains(x, z)) Assert.Equal(without[x + z * Size], _world.Height[x, z]);
        Assert.Empty(PoisBesideTown.TooClose(_world, Library, [Plan(60)]));
    }

    [Fact]
    public void A_poi_that_reaches_onto_a_tile_leaves_no_hole_in_the_town()
    {
        Add("shop", TownEdge - 10, 360);

        Build(Plan(60));

        foreach (var t in Tiles) AssertLevel(_world, t.Cells, 60);
    }

    // Three tiles at 40 m. The POI is to the east, at another height.
    [Theory]
    [InlineData(1, 1, false)]
    [InlineData(1, 2, true)]
    [InlineData(1, -2, true)]
    [InlineData(0, 2, true)]
    [InlineData(3, 2, true)]
    [InlineData(4, 2, false)]
    [InlineData(30, 20, true)]
    [InlineData(30, -20, true)]
    [InlineData(31, 20, false)]
    [InlineData(105, 70, true)]
    [InlineData(110, 110, false)]
    public void A_poi_is_too_close_when_the_bank_beside_it_would_be_steep(int gap, int rise, bool warned)
    {
        var poi = Add("shop", TownEdge + gap, 360, 40 + rise);

        var found = PoisBesideTown.TooClose(_world, Library, [Plan(40)]);

        if (warned) Assert.Equal(new PoiBesideTown("shop", Footprint(poi), gap, rise), Assert.Single(found));
        else Assert.Empty(found);
    }

    [Fact]
    public void The_warning_follows_the_world_and_the_plan()
    {
        var near = Add("shop", 460, 200, 60);
        var alsoNear = Add("gas_station", 460, 300, 70);
        var goes = Add("shop", 455, 400, 60);
        Add("rwg_bridge_tile_01", 455, 500, 60);
        var plan = Plan(40);
        plan.Removed.Add(goes);
        string[] Names() => [.. PoisBesideTown.TooClose(_world, Library, [plan]).Select(p => p.Name)];

        // As near as the shop, but higher.
        Assert.Equal(["gas_station", "shop"], Names());

        near.Position = near.Position with { X = near.Position.X + 200 };
        Assert.Equal(["gas_station"], Names());
        _world.Prefabs.Remove(alsoNear);
        Assert.Empty(Names());
    }

    [Fact]
    public void A_poi_near_two_towns_is_named_once_with_its_steepest_bank()
    {
        // 10 m from the first town and 20 m from the second.
        Add("shop", 460, 360, 60);
        var second = Plan(20, new TownTile(0, 0, 510, 300));

        foreach (var plans in new TownPlan[][] { [Plan(45), second], [second, Plan(45)] })
        {
            var poi = Assert.Single(PoisBesideTown.TooClose(_world, Library, plans));
            Assert.Equal((20f, 40), (poi.Gap, poi.Rise));
        }
    }

    private static PoiBesideTown Poi(string name, float gap, int rise) => new(name, new(0, 0, 1, 1), gap, rise);

    [Fact]
    public void The_warning_names_three_pois_and_counts_the_rest()
    {
        PoiBesideTown[] pois = [Poi("house_modern_23", 11.6f, -14), Poi("gas_station_05", 5, 11), Poi("a", 6, 9), Poi("b", 7, 9), Poi("c", 8, 9)];
        Assert.Null(ToolCardText.SteepBanks([]));
        Assert.Null(GenerateSettingsText.PoisBesideTowns([], 3));
        Assert.Equal("1 POI is close to the town at a different height, so a steep bank will form beside it: house_modern_23 (12 m away, 14 m lower)",
            ToolCardText.SteepBanks(pois[..1]));
        Assert.Equal("2 POIs are close to the town at a different height, so a steep bank will form beside them: "
            + "house_modern_23 (12 m away, 14 m lower), gas_station_05 (5 m away, 11 m higher)", ToolCardText.SteepBanks(pois[..2]));
        Assert.EndsWith("a (6 m away, 9 m higher)", ToolCardText.SteepBanks(pois[..3]));
        Assert.EndsWith("a (6 m away, 9 m higher) and 1 more", ToolCardText.SteepBanks(pois[..4]));
        Assert.EndsWith("a (6 m away, 9 m higher) and 2 more", ToolCardText.SteepBanks(pois));
        Assert.Equal("1 POI is close to a town at a different height, so a steep bank will form beside it: gas_station_05 (5 m away, 11 m higher).",
            GenerateSettingsText.PoisBesideTowns(pois[1..2], 2));
        Assert.StartsWith("3 cells left out for water; 1 POI is close", ToolCardText.TownWarning(3, ["3 cells left out for water", ToolCardText.SteepBanks(pois[..1])!]).Text);
    }
}
