using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Validate;

namespace MapEditor.Core.Tests;

/// <summary>Placing prefabs leaves drawn roads as they are; a prefab that meets a road takes its height instead.</summary>
public sealed class PrefabRoadTests
{
    private static readonly PrefabInfo StreetTile = new("rwg_tile_test_straight", "RWGTiles", new Int3(150, 22, 150), -12, 0, 0, ["streettile"], null);

    private static float H(World world, int x, int z) => World.HeightToMetres(world.Height[x, z]);

    /// <summary>A flat 40 m world with an east-west strip of road-layer paint along z = 300.</summary>
    private static World WorldWithStrip(RoadType paint = RoadType.Asphalt, int height = 43)
    {
        var world = new World { Name = "T", Size = 600, Height = new Grid<ushort>(600, 600) };
        Array.Fill(world.Height.Data, World.MetresToHeight(40));
        world.Roads = new Grid<byte>(600, 600);
        for (int z = 295; z < 305; z++)
            for (int x = 0; x < 600; x++)
            {
                world.Roads[x, z] = (byte)paint;
                world.Height[x, z] = World.MetresToHeight(height);
            }
        return world;
    }

    [Fact]
    public void Flattening_beside_a_road_leaves_the_road_as_it_was()
    {
        var world = WorldWithStrip();
        PrefabPlacer.Flatten(world, new GridRect(200, 308, 240, 348), 46, PrefabPlacer.StreetTileBlend, new EditSession("Place"));

        for (int x = 150; x < 300; x += 5)
            for (int z = 295; z < 305; z++)
                Assert.Equal(43, H(world, x, z), 2);
        // Away from the road the blend still runs.
        Assert.InRange(H(world, 220, 360), 44, 46);
        // Beside the road it eases in: little next to the road's edge, more a few metres out.
        Assert.InRange(H(world, 220, 294), 40, 40.5f);
        Assert.InRange(H(world, 220, 280), 41.5f, 46);
    }

    [Fact]
    public void A_poi_that_meets_a_road_takes_its_height()
    {
        var world = WorldWithStrip();
        var poi = new PrefabInfo("trader_joel", "POIs", new Int3(40, 20, 40), -2, 0, 0, ["trader"], null);
        var library = PrefabLibrary.Of([poi]);

        // Its south edge (z 306) is 2 m from the road's north edge (z 304).
        var touching = PrefabPlacer.SpotAt(world, library, poi, 220, 326, 0, out _);
        Assert.Equal(PrefabPlacer.PrefabY(poi, 43), touching.Y);
        PrefabPlacer.Place(world, poi, touching, flatten: true, new EditSession("Place"));
        Assert.Equal(43, H(world, 220, 326), 2);
        Assert.Equal(43, H(world, 220, 300), 2);

        // Well away from the road it sits on the ground.
        var away = PrefabPlacer.SpotAt(world, library, poi, 220, 450, 0, out _);
        Assert.Equal(PrefabPlacer.PrefabY(poi, 40), away.Y);
    }
    [Fact]
    public void A_road_level_with_the_prefab_is_not_flagged()
    {
        var world = WorldWithStrip();
        Assert.Equal(0, PrefabPlacer.RoadMismatch(world, new GridRect(200, 305, 240, 345), 43), 2);
        Assert.Equal(0, PrefabPlacer.RoadMismatch(world, new GridRect(200, 320, 240, 360), 40), 2); // no road within 3 m
    }

    [Fact]
    public void A_one_block_step_to_the_road_is_not_flagged()
    {
        // RWG leaves many 1 m steps between a POI and the road beside it; only bigger ones are worth fixing.
        var world = WorldWithStrip();
        var cells = new GridRect(200, 305, 240, 345);
        Assert.False(PrefabPlacer.RoadMismatch(world, cells, 42) > PrefabPlacer.RoadStep);
        Assert.False(PrefabPlacer.RoadMismatch(world, cells, 44) > PrefabPlacer.RoadStep);
        Assert.True(PrefabPlacer.RoadMismatch(world, cells, 41) > PrefabPlacer.RoadStep);
        Assert.True(PrefabPlacer.RoadMismatch(world, cells, 45) > PrefabPlacer.RoadStep);
    }

    [Fact]
    public void Validate_warns_at_a_step_across_a_road_away_from_prefabs()
    {
        var world = WorldWithRoadStep();
        var library = PrefabLibrary.Of([StreetTile]);

        var issue = Assert.Single(WorldValidator.Validate(world, library), i => i.Message.Contains("step of 2.0 m across the road"));
        Assert.Equal(IssueSeverity.Warning, issue.Severity);
        Assert.InRange(issue.X!.Value, 299, 300);
        Assert.InRange(issue.Z!.Value, 295, 304);
        Assert.Null(issue.Fix);
    }

    [Fact]
    public void Validate_skips_a_road_step_under_a_known_prefab()
    {
        var world = WorldWithRoadStep();
        world.Prefabs.Add(PrefabOverRoadStep(world, StreetTile.Name));
        var library = PrefabLibrary.Of([StreetTile]);

        Assert.DoesNotContain(WorldValidator.Validate(world, library), i => i.Message.Contains("across the road"));
    }

    [Theory]
    [InlineData(100, 160)]
    [InlineData(210, 100)]
    public void Validate_skips_a_road_step_inside_the_unknown_prefab_margin(int librarySide, int corner)
    {
        var world = WorldWithRoadStep();
        world.Prefabs.Add(new PrefabInstance
        {
            Name = "modded_tile",
            Position = new Int3(world.GridToWorld(corner), 40, world.GridToWorld(corner)),
        });
        var library = PrefabLibrary.Of([StreetTile with { Size = new Int3(100, 22, librarySide) }]);

        var issues = WorldValidator.Validate(world, library);
        Assert.DoesNotContain(issues, i => i.Message.Contains("across the road"));
        Assert.Contains(issues, i => i.Message.Contains("is not in the game folder") && i.Message.StartsWith("modded_tile"));
        Assert.DoesNotContain(issues, i => i.Severity == IssueSeverity.Info);
    }

    [Fact]
    public void Validate_does_not_widen_the_unknown_prefab_margin_for_a_tall_prefab()
    {
        // A prefab 210 high but 100 wide keeps the margin at 150, which ends before the step at x = 300.
        var world = WorldWithRoadStep();
        world.Prefabs.Add(new PrefabInstance
        {
            Name = "modded_tile",
            Position = new Int3(world.GridToWorld(100), 40, world.GridToWorld(100)),
        });
        var library = PrefabLibrary.Of([StreetTile with { Size = new Int3(100, 210, 100) }]);

        Assert.Contains(WorldValidator.Validate(world, library), i => i.Message.Contains("across the road"));
    }

    [Fact]
    public void Validate_warns_about_a_road_step_outside_the_unknown_prefab_margin()
    {
        var world = WorldWithRoadStep();
        world.Prefabs.Add(PrefabOverRoadStep(world, "modded_tile"));
        world.Prefabs.Add(new PrefabInstance
        {
            Name = StreetTile.Name,
            Position = new Int3(world.GridToWorld(20), 40, world.GridToWorld(20)),
        });
        for (int z = 295; z < 305; z++)
            for (int x = 480; x < world.Size; x++)
                world.Height[x, z] = World.MetresToHeight(47);
        var library = PrefabLibrary.Of([StreetTile]);

        var issues = WorldValidator.Validate(world, library);
        var issue = Assert.Single(issues, i => i.Message.Contains("across the road"));
        Assert.Equal(479, issue.X);
    }

    [Theory]
    [InlineData(true, false, "The game folder is not set, so prefabs and road steps were not checked.")]
    [InlineData(false, false, "The game folder is not set, so prefabs were not checked.")]
    [InlineData(true, true, "The game folder is not set, so prefabs, road steps and dry ground under distant water were not checked.")]
    [InlineData(false, true, "The game folder is not set, so prefabs and dry ground under distant water were not checked.")]
    public void Validate_skips_road_steps_with_prefabs_and_an_empty_library(bool hasRoads, bool hasWater, string message)
    {
        var world = WorldWithRoadStep();
        world.Prefabs.Add(PrefabOverRoadStep(world, "modded_tile"));
        if (!hasRoads) world.Roads = null;
        world.Water = hasWater ? new Grid<byte>(world.Size, world.Size) : null;

        var issues = WorldValidator.Validate(world, PrefabLibrary.Empty);
        Assert.DoesNotContain(issues, i => i.Message.Contains("across the road"));
        Assert.Contains(issues, i => i.Severity == IssueSeverity.Info && i.Message == message);
    }

    [Fact]
    public void Validate_warns_about_a_road_step_with_an_empty_library_and_no_prefabs()
    {
        var world = WorldWithRoadStep();

        Assert.Single(WorldValidator.Validate(world, PrefabLibrary.Empty), i => i.Message.Contains("across the road"));
    }

    [Fact]
    public void Validate_has_no_road_step_message_with_an_unknown_prefab_and_no_road_layer()
    {
        var world = WorldWithRoadStep();
        world.Roads = null;
        world.Prefabs.Add(PrefabOverRoadStep(world, "modded_tile"));

        var issues = WorldValidator.Validate(world, PrefabLibrary.Of([StreetTile]));
        Assert.DoesNotContain(issues, i => i.Message.Contains("across the road") || i.Message.Contains("road steps", StringComparison.OrdinalIgnoreCase));
    }

    private static World WorldWithRoadStep()
    {
        // Two lengths of road meet 2 m apart in height at x = 300.
        var world = WorldWithStrip();
        for (int z = 295; z < 305; z++)
            for (int x = 300; x < 600; x++)
                world.Height[x, z] = World.MetresToHeight(45);
        return world;
    }

    private static PrefabInstance PrefabOverRoadStep(World world, string name) =>
        new() { Name = name, Position = new Int3(world.GridToWorld(225), 40, world.GridToWorld(250)) };

    [Fact]
    public void Validate_skips_the_road_level_warning_for_a_bridge_over_a_road()
    {
        var world = WorldWithStrip();
        var bridge = new PrefabInfo(BridgeOp.Tile, "POIs", new Int3(14, 14, 9), -1, 0, 0, ["rwgonly"], null);
        var poi = new PrefabInfo("plain_poi", "POIs", bridge.Size, -1, 0, 0, [], null);
        var library = PrefabLibrary.Of([bridge, poi]);
        var position = new Int3(world.GridToWorld(220), 65, world.GridToWorld(297));
        world.Prefabs.Add(new PrefabInstance { Name = bridge.Name, Position = position });

        Assert.DoesNotContain(WorldValidator.Validate(world, library), i => i.Fix?.Kind == FixKind.LevelRoad);

        world.Prefabs.Clear();
        var ordinary = new PrefabInstance { Name = poi.Name, Position = position };
        world.Prefabs.Add(ordinary);

        var issue = Assert.Single(WorldValidator.Validate(world, library), i => i.Fix?.Kind == FixKind.LevelRoad);
        Assert.Equal(IssueSeverity.Warning, issue.Severity);
        Assert.Equal(new IssueFix(FixKind.LevelRoad, ordinary), issue.Fix);
    }

    [Fact]
    public void Validate_skips_the_road_level_warning_for_a_wreck_on_a_bridge_deck()
    {
        // A deck tile over the road, 22 m above it, with a car wreck on the deck (#319).
        var world = WorldWithStrip();
        var bridge = new PrefabInfo(BridgeOp.Tile, "POIs", new Int3(14, 14, 9), -1, 0, 0, ["rwgonly"], null);
        var car = new PrefabInfo("player_start1", "POIs", new Int3(6, 1, 2), 0, 0, 0, ["navonly"], null);
        var library = PrefabLibrary.Of([bridge, car]);
        world.Prefabs.Add(new PrefabInstance { Name = bridge.Name, Position = new Int3(world.GridToWorld(220), 65, world.GridToWorld(297)) });
        var wreck = new PrefabInstance { Name = car.Name, Position = new Int3(world.GridToWorld(224), 65, world.GridToWorld(300)) };
        world.Prefabs.Add(wreck);

        Assert.DoesNotContain(WorldValidator.Validate(world, library), i => i.Fix?.Kind == FixKind.LevelRoad);

        // The same wreck with no bridge under it is off the road's level.
        world.Prefabs.RemoveAt(0);
        var issue = Assert.Single(WorldValidator.Validate(world, library), i => i.Fix?.Kind == FixKind.LevelRoad);
        Assert.Equal(new IssueFix(FixKind.LevelRoad, wreck), issue.Fix);
    }

    [Fact]
    public void A_road_sloping_past_the_prefab_is_flagged()
    {
        var world = WorldWithStrip();
        // The road climbs 5% eastwards: 40 m long frontage, 2 m rise.
        for (int z = 295; z < 305; z++)
            for (int x = 0; x < 600; x++) world.Height[x, z] = World.MetresToHeight(30 + x * 0.05f);
        var cells = new GridRect(200, 305, 240, 345);
        int ground = PrefabPlacer.RoadGround(world, cells)!.Value;
        Assert.Equal(41, ground);
        Assert.InRange(PrefabPlacer.RoadMismatch(world, cells, ground), 1.0f, 1.2f);
        Assert.True(PrefabPlacer.RoadMismatch(world, cells, ground) > PrefabPlacer.RoadStep);
    }

    [Fact]
    public void A_river_path_does_not_set_prefab_ground()
    {
        var world = WorldWithStrip(RoadType.Water, 35);
        var cells = new GridRect(200, 305, 240, 345);

        Assert.Null(PrefabPlacer.RoadGround(world, cells));
    }

    [Fact]
    public void A_river_path_does_not_cause_a_road_mismatch()
    {
        var world = WorldWithStrip(RoadType.Water, 35);
        var cells = new GridRect(200, 305, 240, 345);

        Assert.Equal(0f, PrefabPlacer.RoadMismatch(world, cells, 40));
    }

    [Fact]
    public void Flattening_beside_a_river_path_blends_across_it()
    {
        var world = WorldWithStrip(RoadType.Water, 35);
        var unpainted = world.Clone();
        unpainted.Roads = new Grid<byte>(world.Size, world.Size);
        var cells = new GridRect(200, 305, 240, 345);

        PrefabPlacer.Flatten(unpainted, cells, 40, PrefabPlacer.PoiBlend, new EditSession("Place"));
        PrefabPlacer.Flatten(world, cells, 40, PrefabPlacer.PoiBlend, new EditSession("Place"));

        Assert.Equal(unpainted.Height.Data, world.Height.Data);
    }
}
