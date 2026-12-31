using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Outskirts;

namespace MapEditor.Core.Tests;

/// <summary>Which POIs are in the same town more than once, for the map, the placing line and the info card (#1055).</summary>
public sealed class TownPoisTests
{
    private const int Cell = TownSiteStage.Cell;
    private const string Tile = "rwg_tile_rural_cap";

    private static readonly PrefabLibrary Library = PrefabLibrary.Of([
        Info(Tile, Cell), Info("house", 20), Info("farm", 20), Info("shed", 20), Info("depot", 20) with { TraderArea = true },
        Info("part_light", 1) with { Tags = ["part"] }, Info(BridgeOp.Tile, 20), Info(BridgeOp.End, 20), Info(TunnelPrefabs.NamePrefix + "a", 20),
    ]);

    private readonly World _world = TestWorlds.Blank(3000);
    private readonly GeneratorSettings _settings = new();

    private static PrefabInfo Info(string name, int size) => new(name, "", new Int3(size, 10, size), 0, 0, 0, [], null);

    /// <summary>Adds a prefab with its south-west corner at a place in grid metres.</summary>
    private PrefabInstance Add(string name, int x, int z)
    {
        var prefab = new PrefabInstance { Name = name, Position = new Int3(_world.GridToWorld(x), 40, _world.GridToWorld(z)) };
        _world.Prefabs.Add(prefab);
        return prefab;
    }

    private void AddTiles(params (int Cx, int Cz)[] cells)
    {
        foreach (var (cx, cz) in cells) Add(Tile, cx * Cell, cz * Cell);
    }

    private TownPois Index() => TownPois.Of(_world, Library, _settings);

    private IReadOnlyList<PrefabInstance> CopiesAt(string name, int x, int z, params PrefabInstance[] except) =>
        Index().CopiesAt(_world, Library.Find(name)!, new PrefabSpot(_world.GridToWorld(x), 40, _world.GridToWorld(z), 0), except);

    [Fact]
    public void Two_copies_in_one_town_repeat_whatever_the_case_of_the_name()
    {
        AddTiles((1, 1), (2, 1));
        var one = Add("house", 160, 160);
        var two = Add("HOUSE", 400, 160);
        var farm = Add("farm", 200, 200);

        var index = Index();

        Assert.Equal([one, two], index.Repeated);
        Assert.Equal((2, 2, 1), (index.CountInTown(one), index.CountInTown(two), index.CountInTown(farm)));
        Assert.Equal([one, two], CopiesAt("house", 300, 200));
        Assert.Equal([farm], CopiesAt("farm", 300, 200));
        Assert.Empty(CopiesAt("shed", 300, 200));
    }

    [Fact]
    public void The_same_poi_in_two_towns_or_in_the_wilderness_does_not_repeat()
    {
        AddTiles((1, 1), (4, 1));
        var one = Add("house", 160, 160);
        Add("house", 610, 160);
        var wild = Add("house", 1500, 1500);
        Add("house", 1600, 1500);

        var index = Index();

        Assert.Empty(index.Repeated);
        Assert.Equal((1, 0), (index.CountInTown(one), index.CountInTown(wild)));
        Assert.Equal([one], CopiesAt("house", 200, 200));
        Assert.Empty(CopiesAt("house", 1550, 1550));
    }

    [Fact]
    public void A_world_without_street_tiles_has_no_towns()
    {
        var house = Add("house", 160, 160);
        Add("house", 200, 160);

        Assert.Same(TownPois.None, Index());
        Assert.Equal(0, TownPois.None.CountInTown(house));
        Assert.Empty(CopiesAt("house", 180, 160));
    }

    [Fact]
    public void The_centre_of_the_footprint_says_which_town_a_poi_is_in()
    {
        AddTiles((1, 1));
        var inside = Add("house", 289, 160); // its centre is at 299 of 150 to 300
        var outside = Add("house", 290, 200);

        Assert.Equal((1, 0), (Index().CountInTown(inside), Index().CountInTown(outside)));
        Assert.Single(CopiesAt("house", 289, 250));
        Assert.Empty(CopiesAt("house", 290, 250));
    }

    [Theory]
    [InlineData("depot")]
    [InlineData("part_light")]
    [InlineData(BridgeOp.Tile)]
    [InlineData(BridgeOp.End)]
    [InlineData(TunnelPrefabs.NamePrefix + "a")]
    [InlineData(Tile)]
    [InlineData("not_installed")]
    public void Traders_parts_tiles_and_bridge_and_tunnel_pieces_do_not_count(string name)
    {
        AddTiles((1, 1), (2, 1));
        var one = name == Tile ? _world.Prefabs[0] : Add(name, 160, 160);
        if (name != Tile) Add(name, 200, 160);

        var index = Index();

        Assert.Empty(index.Repeated);
        Assert.Equal(0, index.CountInTown(one));
        if (Library.Find(name) is not null) Assert.Empty(CopiesAt(name, 180, 180));
    }

    [Fact]
    public void Pois_of_a_placed_group_count()
    {
        AddTiles((1, 1));
        var one = Add("house", 160, 160);
        var two = Add("house", 200, 160);
        two.Group = new PlacedPoiGroup(Guid.NewGuid(), "Block", 40, []);

        Assert.Equal([one, two], Index().Repeated);
    }

    [Fact]
    public void The_dragged_prefab_and_the_replaced_ones_are_left_out()
    {
        AddTiles((1, 1));
        var dragged = Add("house", 160, 160);
        var replaced = Add("house", 200, 160);
        var stays = Add("house", 240, 160);

        Assert.Equal([dragged, replaced, stays], CopiesAt("house", 200, 162));
        Assert.Equal([stays], CopiesAt("house", 200, 162, dragged, replaced));
    }

    // ---- organic towns ----

    private static TownOutskirts Outskirts(GridRect area, params PrefabInstance[] built) =>
        new() { Area = area, Prefabs = [.. built.Select(PlacedPrefab.Of)] };

    /// <summary>A town with a street tile in its south-west cell (or none) and outskirts on the cells round it.</summary>
    private void AddOrganic(bool stage, int cx, int cz, params PrefabInstance[] built)
    {
        var record = Outskirts(new GridRect(cx, cz, cx + 3, cz + 3).Scale(Cell), built);
        if (!stage)
        {
            record.Tiles = [[cx * Cell, cz * Cell]];
            _settings.DrawnOutskirts.Add(record);
            return;
        }
        // Built isn't set: undo sets it after the map has asked.
        _settings.Sites.Add(new()
        {
            Cells = [[cx, cz]], Outskirts = record,
            Land = [.. from z in Enumerable.Range(cz, 3) from x in Enumerable.Range(cx, 3) where (x, z) != (cx, cz) select new[] { x, z }],
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_outskirts_of_an_organic_town_are_one_town_with_its_tiles(bool stage)
    {
        AddTiles((1, 1));
        var core = Add("house", 160, 160);
        var built = Add("house", 400, 400);
        var byHand = Add("house", 500, 200);
        Add("house", 700, 200);
        AddOrganic(stage, 1, 1, built);

        Assert.Equal([core, built, byHand], Index().Repeated);
        Assert.Equal([core, built, byHand], CopiesAt("house", 450, 450));
        Assert.Empty(CopiesAt("house", 700, 300));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Outskirts_whose_tiles_are_gone_are_no_town(bool stage)
    {
        AddTiles((10, 10));
        var built = Add("house", 400, 400);
        Add("house", 500, 200);
        AddOrganic(stage, 1, 1, built);

        Assert.Empty(Index().Repeated);
    }

    [Fact]
    public void A_stage_town_without_known_land_uses_its_area()
    {
        AddTiles((1, 1));
        var core = Add("house", 160, 160);
        var byHand = Add("house", 500, 200);
        AddOrganic(stage: true, 1, 1);
        _settings.Sites[0].Land = null;

        Assert.Equal([core, byHand], Index().Repeated);
    }

    [Fact]
    public void An_organic_town_stays_one_when_a_tile_in_its_middle_is_gone()
    {
        AddTiles((1, 1), (3, 1));
        var west = Add("house", 160, 160);
        var east = Add("house", 460, 160);
        Assert.Empty(Index().Repeated);

        AddOrganic(stage: false, 1, 1);
        _settings.DrawnOutskirts[0].Tiles = [[150, 150], [300, 150], [450, 150]];

        Assert.Equal([west, east], Index().Repeated);
    }

    [Fact]
    public void A_box_of_outskirts_that_reaches_over_another_town_takes_none_of_its_pois()
    {
        // The box of the first reaches over the second's tile, its land and a POI that it was built with.
        AddTiles((1, 1), (3, 3));
        var first = Add("house", 160, 160);
        var onTile = Add("house", 460, 460);
        var built = Add("house", 310, 500);
        AddOrganic(stage: false, 1, 1);
        _settings.Sites.Add(new() { Cells = [[3, 3]], Land = [[3, 2]], Outskirts = Outskirts(new GridRect(2, 2, 4, 4).Scale(Cell), built) });
        var onLand = Add("house", 460, 310);

        var index = Index();

        Assert.Equal([onTile, built, onLand], index.Repeated);
        Assert.Equal(1, index.CountInTown(first));
        Assert.Equal([onTile, built, onLand], CopiesAt("house", 500, 500));
        Assert.Equal([first], CopiesAt("house", 310, 160));
    }

    // ---- when it is asked ----

    [Fact]
    public async Task The_world_is_held_only_while_a_background_edit_runs()
    {
        var edits = new EditRunner(new UndoStack());
        bool during = false;
        Assert.False(_world.IsHeld);

        Assert.True(await edits.RunInBackgroundAsync(_world, "Stage", _ => during = _world.IsHeld, cancel: TestContext.Current.CancellationToken));
        Assert.True(during);
        Assert.False(_world.IsHeld);

        Assert.False(await edits.RunInBackgroundAsync(_world, "Stage", _ => throw new OperationCanceledException(), cancel: TestContext.Current.CancellationToken));
        Assert.False(_world.IsHeld);
    }

    [Theory]
    [InlineData(0, "")]
    [InlineData(1, "Already in this town: 1")]
    [InlineData(2, "Already in this town: 2")]
    public void The_placing_line_tells_the_copies(int copies, string text) => Assert.Equal(text, PrefabCardText.AlreadyInTown(copies));

    [Theory]
    [InlineData(0, 0, "")]
    [InlineData(0, 1, "")]
    [InlineData(0, 3, "This town has 3 of this POI.")]
    [InlineData(1, 2, "1 prefab on it moves with it. This town has 2 of this POI.")]
    public void The_card_tells_how_many_the_town_has(int riders, int inTown, string note) =>
        Assert.Equal(note, PrefabCardText.Placed(Library.Find("house")!, new PrefabSpot(0, 40, 0, 0), [], riders, inTown).Note);
}
