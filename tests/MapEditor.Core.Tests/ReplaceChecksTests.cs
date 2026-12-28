using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

/// <summary>Replacing a prefab with a bigger one checks what the new one stands on (#998).</summary>
public sealed class ReplaceChecksTests
{
    private static readonly PrefabInfo Shop = new("shop", "POIs", new Int3(20, 10, 20), -1, 0, 1, ["rural"], null);
    private static readonly PrefabInfo House = Shop with { Name = "house" };
    private static readonly PrefabInfo Factory = Shop with { Name = "factory", Size = new Int3(60, 20, 60) };
    private static readonly PrefabInfo Car = new("part_car", "Parts", new Int3(3, 2, 5), 0, 0, 0, ["part"], null);
    private static readonly PrefabInfo Tile = new("rwg_tile_a", "RWGTiles", new Int3(150, 22, 150), -12, 0, 0, ["streettile"], null);
    private static readonly PrefabInfo OtherTile = Tile with { Name = "rwg_tile_b" };
    private static readonly PrefabInfo BigTile = Tile with { Name = "rwg_tile_big", Size = new Int3(300, 22, 150) };
    private static readonly PrefabLibrary Library = PrefabLibrary.Of([Shop, House, Factory, Car, Tile, OtherTile, BigTile]);

    private readonly World _world = TestWorlds.Flat(1024);
    private readonly UndoStack _undo = new();
    private readonly EditRunner _edits;
    private Exception? _error;

    public ReplaceChecksTests()
    {
        for (int z = 0; z < _world.Size; z++)
            for (int x = 0; x < _world.Size; x++) _world.Height[x, z] = World.MetresToHeight(38 + x / 256f);
        _edits = new EditRunner(_undo);
        _edits.Failed += (_, e) => _error = e.Error;
    }

    private PrefabInstance Add(string name, int x, int z, PlacedPoiGroup? group = null)
    {
        var p = new PrefabInstance { Name = name, Position = new Int3(x, 40, z), Group = group };
        _world.Prefabs.Add(p);
        return p;
    }

    private static PlacedPoiGroup Group(params PrefabInfo[] facts) => new(Guid.NewGuid(), "Camp", 40, []) { Facts = PlacedGroupSites.Facts(facts) };

    private (string, Int3, int)[] Listed() => [.. _world.Prefabs.Select(p => (p.Name, p.Position, p.Rotation))];

    private PrefabInstance Replace(PrefabInstance old, PrefabInfo info, BridgeOwners? bridges = null, StoredPrefabInfo? stored = null)
    {
        PrefabInstance placed = null!;
        Assert.True(_edits.Run(_world, "Replace", s =>
            placed = PrefabPlacer.Replace(_world, Library, old, info, flatten: true, s, stored, bridges).Prefab), _error?.Message);
        return placed;
    }

    /// <summary>The plan and the edit refuse for the same reason, and nothing changes.</summary>
    private string Refused(PrefabInstance old, PrefabInfo info, BridgeOwners? bridges = null)
    {
        var prefabs = _world.Prefabs.ToArray();
        var listed = Listed();
        var heights = _world.Height.Data.ToArray();

        var plan = PrefabPlacer.PlanReplace(_world, Library, old, info, bridges);
        Assert.NotNull(plan.Blocked);
        Assert.False(_edits.Run(_world, "Replace", s => PrefabPlacer.Replace(_world, Library, old, info, true, s, bridges: bridges)));

        Assert.Equal(plan.Blocked, Assert.IsType<EditRefusedException>(_error).Message);
        Assert.Equal(prefabs, _world.Prefabs);
        Assert.Equal(listed, Listed());
        Assert.Equal(heights, _world.Height.Data);
        Assert.False(_undo.CanUndo);
        return plan.Blocked;
    }

    [Fact]
    public void Covered_pois_go_with_their_parts_and_one_undo_brings_all_back()
    {
        // The factory lands on (-20, -20) to (40, 40).
        Add("house", -18, -18);
        Add("part_car", -10, -10);
        var far = Add("house", 200, 200);
        var old = Add("shop", 0, 0);
        Add("part_car", 5, 5);
        Add("house", 22, -10);
        var beside = Add("house", 40, 0);
        var listed = Listed();
        var heights = _world.Height.Data.ToArray();

        var plan = PrefabPlacer.PlanReplace(_world, Library, old, Factory);
        Assert.Equal(listed, Listed());
        var placed = Replace(old, Factory);

        Assert.Equal([far, placed, beside], _world.Prefabs);
        Assert.Equal(new Int3(-20, 40, -20), placed.Position);
        Assert.Equal(plan.Spot.Position, placed.Position);
        Assert.Equal(World.MetresToHeight(40), _world.Height[_world.WorldToGrid(-15), _world.WorldToGrid(-15)]);
        Assert.Equal("Replaced shop with factory and removed 2 POIs it covers: house, house.", plan.Done);

        Assert.NotNull(_undo.Undo());
        Assert.False(_undo.CanUndo);
        Assert.Equal(listed, Listed());
        Assert.Equal(heights, _world.Height.Data);
    }

    [Fact]
    public void A_poi_that_is_only_partly_covered_stays_with_a_warning()
    {
        var old = Add("shop", 0, 0);
        var partly = Add("house", 35, 0);

        var plan = PrefabPlacer.PlanReplace(_world, Library, old, Factory);
        Assert.Equal(["overlaps house"], plan.Warnings);
        Assert.Equal("Replaced shop with factory. Warning: overlaps house", plan.Done);

        Assert.Equal([Replace(old, Factory), partly], _world.Prefabs);
    }

    [Theory]
    [InlineData(false, "Replaced shop with factory and removed 1 POI it covers: house.")]
    [InlineData(true, "Replaced rwg_tile_a with rwg_tile_big and removed 1 street tile it covers: rwg_tile_b.")]
    public void The_status_counts_one(bool tiles, string text)
    {
        var old = Add(tiles ? Tile.Name : Shop.Name, 0, 0);
        Add(tiles ? OtherTile.Name : House.Name, tiles ? 150 : 15, 0);
        Assert.Equal(text, PrefabPlacer.PlanReplace(_world, Library, old, tiles ? BigTile : Factory).Done);
    }

    [Fact]
    public void A_poi_of_the_same_size_does_not_meet_itself_or_its_parts()
    {
        var old = Add("shop", 0, 0);
        Add("part_car", 5, 5);

        var plan = PrefabPlacer.PlanReplace(_world, Library, old, House);
        Assert.Null(plan.Blocked);
        Assert.Empty(plan.Covered);
        Assert.Equal("Replaced shop with house.", plan.Done);
        Assert.Equal([Replace(old, House)], _world.Prefabs);
    }

    [Fact]
    public void A_missing_old_prefab_does_not_meet_itself()
    {
        var stored = new StoredPrefabInfo("missing", new Int3(20, 10, 20), -1, 0, [], 0, false, false, false);
        Add("house", 22, 0);
        var old = Add("missing", 0, 0);
        Add("part_car", 5, 5);

        var plan = PrefabPlacer.PlanReplace(_world, Library, old, Factory, stored: stored);
        Assert.Equal("Replaced missing with factory and removed 1 POI it covers: house.", plan.Done);
        var placed = Replace(old, Factory, stored: stored);
        Assert.Equal([placed], _world.Prefabs);
        Assert.Equal(new Int3(-20, 40, -20), placed.Position);
    }

    [Fact]
    public void A_poi_is_fitted_to_the_lot_of_its_tile_and_not_to_one_of_the_old_poi()
    {
        PrefabInfo WithLot(PrefabInfo info, int start, int size) => info with
        {
            Markers = [new PrefabMarker(new Int3(start, 12, start), new Int3(size, 0, size), MarkerType.POISpawn, "1")],
        };
        var library = PrefabLibrary.Of([WithLot(Shop, 0, 20), House, WithLot(Tile, 10, 40)]);
        // The old shop's own lot comes first in the list. The tile's goes from (10, 10) to (50, 50), its street to the north.
        var old = Add("shop", 20, 20);
        var tile = Add(Tile.Name, 0, 0);

        var plan = PrefabPlacer.PlanReplace(_world, library, old, House);

        Assert.Same(tile, plan.Lot?.Tile);
        Assert.Equal((20, 30), (plan.Spot.X, plan.Spot.Z));
        Assert.Null(plan.Blocked);
    }

    [Fact]
    public void A_street_tile_keeps_its_pois_and_takes_a_covered_tile_with_what_is_on_it()
    {
        var kept = Add("house", 10, 10);
        Add(OtherTile.Name, 150, 0);
        Add("house", 200, 50);
        var old = Add(Tile.Name, 0, 0);
        Add("part_car", 70, 70);

        Assert.Equal([kept, Replace(old, BigTile)], _world.Prefabs);
    }

    [Theory]
    [InlineData(-512, 0)]
    [InlineData(0, -512)]
    [InlineData(492, 0)]
    [InlineData(0, 492)]
    public void A_prefab_past_the_edge_of_the_map_is_refused(int x, int z)
    {
        var old = Add("shop", x, z);
        Assert.Contains("past the edge of the map", Refused(old, Factory));
        Assert.Null(PrefabPlacer.PlanReplace(_world, Library, old, House).Blocked);
    }

    [Theory]
    [InlineData("house", 22)] // covers its middle
    [InlineData("house", 39)] // one metre of it
    [InlineData("gone", 39)] // not in the library: the group has its size
    public void A_poi_over_a_piece_of_a_group_is_refused(string piece, int x)
    {
        var old = Add("shop", 0, 0);
        Add(piece, x, 0, Group(House, House with { Name = "gone" }));
        string reason = Refused(old, Factory);
        Assert.Contains("overlap the placed POI group Camp", reason);
        Assert.Contains("Ungroup or delete Camp first.", reason);
    }

    [Theory]
    [InlineData("house")]
    [InlineData("gone")]
    public void A_poi_that_touches_a_group_is_allowed(string piece)
    {
        var old = Add("shop", 0, 0);
        var member = Add(piece, 40, 0, Group(House, House with { Name = "gone" }));
        Assert.Equal([Replace(old, Factory), member], _world.Prefabs);
    }

    [Fact]
    public void A_poi_on_a_street_tile_of_a_group_is_allowed()
    {
        var tile = Add(Tile.Name, -50, -50, Group(Tile));
        var old = Add("shop", 0, 0);
        Assert.Equal([tile, Replace(old, Factory)], _world.Prefabs);
    }

    [Fact]
    public void A_piece_of_a_group_is_refused() =>
        Assert.Contains("shop is part of a placed POI group.", Refused(Add("shop", 0, 0, Group(Shop)), House));

    /// <summary>A bridge going east from <paramref name="start"/> (world metres) at the shop's height on the map, with a ramp to the west.</summary>
    private BridgeOwners Bridge(int start, float ramp) => new([new PlacedBridge
    {
        Line = _world.WorldToGrid(10), Start = _world.WorldToGrid(start), Pieces = 4, StartRampLength = ramp, EndRampLength = 0,
    }], null);

    [Theory]
    [InlineData(39, 0)] // the deck
    [InlineData(70, 32)] // only the ramp
    public void A_poi_over_a_bridge_or_its_ramp_is_refused(int start, float ramp)
    {
        var old = Add("shop", 0, 0);
        Assert.Contains("would overlap a bridge", Refused(old, Factory, Bridge(start, ramp)));
        Assert.Null(PrefabPlacer.PlanReplace(_world, Library, old, House, Bridge(start, ramp)).Blocked);
    }

    [Fact]
    public void A_poi_that_a_ramp_ends_at_can_be_swapped_for_one_no_bigger()
    {
        // The ramp's round tip reaches into the shop, which goes from 0 to 20.
        var bridges = Bridge(52, 32);
        var old = Add("shop", 0, 0);
        Assert.Contains(bridges.Areas(_world, Library), area => area.X0 < _world.WorldToGrid(20) && area.X1 > _world.WorldToGrid(20));

        Assert.Contains("would overlap a bridge", Refused(old, Factory, bridges));
        Assert.Equal([Replace(old, House, bridges)], _world.Prefabs);
    }

    [Theory]
    [InlineData("house", -5)] // past the map's edge
    [InlineData("house", 0)] // over a metre of a group
    public void A_swap_that_adds_no_overlap_is_allowed(string name, int past)
    {
        int x = past < 0 ? past - _world.Size / 2 : 0;
        var old = Add("shop", x, 0);
        if (past == 0) Add("house", 19, 0, Group(House));
        Assert.Null(PrefabPlacer.PlanReplace(_world, Library, old, Library.Find(name)!).Blocked);
    }

    [Theory]
    [InlineData(22)] // covers its middle
    [InlineData(39)] // one metre of it
    [InlineData(5)] // its middle is on the old shop
    public void A_bridge_prefab_without_a_record_is_refused_too(int x)
    {
        var library = PrefabLibrary.Of([Shop, Factory, House with { Name = "bridge_wood_01", Size = new Int3(10, 10, 10) }]);
        var old = Add("shop", 0, 0);
        Add("bridge_wood_01", x, 0);
        Assert.Contains("would overlap a bridge", PrefabPlacer.PlanReplace(_world, library, old, Factory).Blocked);
    }

    [Fact]
    public void A_part_on_a_poi_can_become_a_poi_that_covers_it()
    {
        var first = Add("house", 200, 200);
        Add("house", 0, 0);
        var old = Add("part_car", 8, 8);
        var last = Add("house", 300, 200);
        var listed = Listed();

        Assert.Equal([first, Replace(old, Factory), last], _world.Prefabs);
        Assert.NotNull(_undo.Undo());
        Assert.Equal(listed, Listed());
    }

    [Fact]
    public void A_poi_that_touches_a_bridge_is_allowed()
    {
        var old = Add("shop", 0, 0);
        Assert.Null(PrefabPlacer.PlanReplace(_world, Library, old, Factory, Bridge(40, 0)).Blocked);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_poi_over_a_bridge_piece_is_refused(bool stage)
    {
        var old = Add("shop", 0, 0);
        PlacedPrefab piece = PlacedPrefab.Of(Add("house", 39, 0));
        var bridges = stage ? new BridgeOwners([], [new HighwayRoad { Kind = HighwayKind.Bridge, Prefabs = [piece] }])
            : new BridgeOwners([new PlacedBridge { Line = 900, Start = 900, Pieces = 2, Prefabs = [piece] }], null);
        Assert.Contains("would overlap a bridge", Refused(old, Factory, bridges));
    }

    [Fact]
    public void A_street_tile_under_a_ramp_can_be_swapped()
    {
        var old = Add(Tile.Name, 0, 0);
        Assert.Equal([Replace(old, OtherTile, Bridge(100, 60))], _world.Prefabs);
    }

    [Fact]
    public void A_street_tile_that_would_take_a_bridge_piece_along_is_refused()
    {
        var old = Add(Tile.Name, 0, 0);
        Add(OtherTile.Name, 150, 0);
        var bridges = new BridgeOwners([], [new HighwayRoad { Kind = HighwayKind.Bridge, Prefabs = [PlacedPrefab.Of(Add("house", 200, 50))] }]);
        Assert.StartsWith("That would replace part of a bridge.", Refused(old, BigTile, bridges));
    }

    [Fact]
    public void A_street_tile_over_part_of_another_is_refused()
    {
        var old = Add(Tile.Name, 0, 0);
        Add(OtherTile.Name, 250, 0);
        Assert.Equal("Street tiles can't overlap: this one would overlap rwg_tile_b. Move or delete that tile first.", Refused(old, BigTile));
    }

    [Fact]
    public void A_street_tile_over_one_of_a_group_is_refused()
    {
        var old = Add(Tile.Name, 0, 0);
        Add(OtherTile.Name, 250, 0, Group(OtherTile));
        Assert.Contains("overlap the placed POI group Camp", Refused(old, BigTile));
    }

    [Fact]
    public void Placing_keeps_its_rules_and_words()
    {
        string? Blocked(PrefabInfo info, int x, BridgeOwners? bridges = null, params PrefabInstance[] ignore)
        {
            var spot = new PrefabSpot(x, 40, 0, 0);
            return PrefabPlacer.Blocked(_world, Library, info, spot, PrefabPlacer.Covered(_world, Library, info, spot, ignore), bridges, ignore);
        }
        var house = Add("house", 0, 0);
        var member = Add("house", 100, 0, Group(House));
        var tile = Add(Tile.Name, 200, 0);
        var owners = new BridgeOwners([], [new HighwayRoad { Kind = HighwayKind.Bridge, Prefabs = [PlacedPrefab.Of(house)] }]);

        Assert.Null(Blocked(Shop, 5));
        Assert.Equal("That would replace part of a bridge. Move it somewhere else, or delete the bridge first.", Blocked(Shop, 5, owners));
        Assert.Equal("Ungroup or delete Camp first.", Blocked(Shop, 105));
        Assert.Null(Blocked(Shop, 105, null, member));
        Assert.Equal("Street tiles can't overlap: this one would overlap rwg_tile_a. Move it clear, or over that tile's middle to replace it.",
            Blocked(OtherTile, 300));
        Assert.Null(Blocked(OtherTile, 300, null, tile));
        Assert.Null(Blocked(OtherTile, 210));

        // A partial overlap and the map's edge stop only Replace.
        Assert.Null(Blocked(Shop, 15, owners));
        Assert.Null(Blocked(Shop, 115));
        Assert.Null(Blocked(Shop, 505));
    }
}
