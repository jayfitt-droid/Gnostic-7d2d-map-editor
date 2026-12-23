using System.Numerics;
using System.Runtime.CompilerServices;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class HighwayStageTests
{
    private const int Size = 4096;

    private static readonly PrefabLibrary Library = PrefabLibrary.Of(MakeLibrary());

    [Theory]
    [InlineData("rwg_tile_gateway_straight2", "straight")]
    [InlineData("rwg_tile_gateway_straight3", "straight")]
    [InlineData("rwg_tile_gateway_straight3a", "straight")]
    [InlineData("rwg_tile_gateway_straight3b", "straight")]
    [InlineData("rwg_tile_gateway_straight4", "straight")]
    [InlineData("rwg_tile_gateway_intersection2", "intersection")]
    [InlineData("rwg_tile_downtown_t_03", "t")]
    [InlineData("rwg_tile_downtown_t_03_signs", "t")]
    [InlineData("rwg_tile_straight", "straight")]
    [InlineData("rwg_tile_my_town_t_02", "t")]
    [InlineData("RWG_TILE_GATEWAY_STRAIGHT3A", "straight")]
    [InlineData("rwg_tile_my_corner_t_02", "t")]
    [InlineData("rwg_tile_test", null)]
    [InlineData("rwg_tile_test_block", null)]
    [InlineData("rwg_straight", null)]
    public void ShapeOf_reads_the_last_matching_shape_word(string name, string? shape)
    {
        int expected = shape is null ? -1 : Array.IndexOf(TownGenerator.ShapeNames, shape);
        Assert.Equal(expected, HighwayStage.ShapeOf(name));
    }

    private static IEnumerable<PrefabInfo> MakeLibrary()
    {
        foreach (var district in new[] { "downtown", "gateway", "oldwest" })
            foreach (var shape in TownGenerator.ShapeNames)
                yield return new PrefabInfo($"rwg_tile_{district}_{shape}", "RWGTiles", new Int3(150, 22, 150), -12, 0, 0, ["streettile"], null);
        yield return new PrefabInfo("rwg_tile_gateway_straight3a", "RWGTiles", new Int3(150, 22, 150), -12, 0, 0, ["streettile"], null);
        yield return new PrefabInfo("rwg_tile_test_block", "RWGTiles", new Int3(150, 22, 150), -12, 0, 0, ["streettile"], null);
    }

    /// <summary>A street tile on the world's 150 m grid, turned so its shape has <paramref name="rotations"/> quarter turns.</summary>
    private static void Tile(World world, string name, int cx, int cz, int rotations)
    {
        var info = Library.Find(name)!;
        world.Prefabs.Add(new PrefabInstance
        {
            Name = name,
            Position = new Int3(world.GridToWorld(cx * 150), 40, world.GridToWorld(cz * 150)),
            Rotation = TownGenerator.TileRotation(info, rotations),
        });
    }

    /// <summary>A one-tile roadside town: a gateway with its street running north-south.</summary>
    private static void Roadside(World world, int cx, int cz) => Tile(world, "rwg_tile_gateway_straight", cx, cz, 0);

    private static void PlaceAtGround(World world, string name, int x, int z, int ground)
    {
        var info = Library.Find(name)!;
        world.Prefabs.Add(new PrefabInstance
        {
            Name = name,
            Position = new Int3(world.GridToWorld(x), PrefabPlacer.PrefabY(info, ground), world.GridToWorld(z)),
        });
    }

    private static HighwayResult Run(World world, HighwayOptions? options, List<HighwayRoad> roads, EditSession? session = null)
    {
        // This library contains road fixtures only. BridgeTests supplies the bridge prefabs.
        options ??= new HighwayOptions();
        options.Bridges = false;
        return HighwayStage.Run(world, options, roads, Library, RwgMixer.Empty, [], session ?? new EditSession("Highways", world));
    }

    private static int Asphalt(World world) => world.Roads?.Data.Count(r => r == (byte)RoadType.Asphalt) ?? 0;

    [Fact]
    public void Cancelling_highways_after_the_first_road_rolls_back()
    {
        var world = TestWorlds.Flat(1024, roads: true);
        var heightsBefore = (ushort[])world.Height.Data.Clone();
        var roadsBefore = (byte[])world.Roads!.Data.Clone();
        var plan = new RoadPlan(1, false, [RoadAt(300), RoadAt(600)], [], []);
        var roads = new List<HighwayRoad>();
        using var cancel = new CancellationTokenSource();
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        Exception? error = null;
        edits.Failed += (_, e) => error = e.Error;
        var progress = new BuildProgress(fraction =>
        {
            Assert.Equal(0.5, fraction);
            Assert.True(Asphalt(world) > 0);
            Assert.Empty(roads);
            cancel.Cancel();
        });

        Assert.False(edits.Run(world, "Build highways", session =>
            HighwayStage.Build(world, plan, roads, Library, RwgMixer.Empty, [], session, progress, cancel.Token)));

        Assert.Equal(cancel.Token, Assert.IsType<OperationCanceledException>(error).CancellationToken);
        Assert.Empty(roads);
        Assert.Equal(heightsBefore, world.Height.Data);
        Assert.Equal(roadsBefore, world.Roads.Data);
        Assert.Null(undo.Undo());

        static PlannedRoad RoadAt(int z)
        {
            List<Vector2> points = [new(250, z), new(750, z)];
            var line = RoadOp.Centreline(points, RoadOp.CornerRounding(RoadType.Asphalt));
            return new PlannedRoad(HighwayKind.Highway, [.. points.Select(p => new RoadPlanPoint(p))],
                [.. line.Select(p => new RoadPlanPoint(p))], false, false);
        }
    }

    private sealed class BuildProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    [Fact]
    public void Towns_are_read_from_the_street_tiles_with_their_open_exits()
    {
        var world = TestWorlds.Flat(Size, water: true);
        // A centre crossroads with a gateway to its north; a lone east-west roadside tile further off.
        Tile(world, "rwg_tile_downtown_intersection", 10, 10, 0);
        Tile(world, "rwg_tile_gateway_straight3a", 10, 11, 0);
        Tile(world, "rwg_tile_gateway_straight", 20, 5, 1);
        // An Old West pair whose streets only face each other.
        Tile(world, "rwg_tile_oldwest_cap", 5, 20, 3);
        Tile(world, "rwg_tile_oldwest_cap", 6, 20, 1);

        var towns = HighwayStage.ReadTowns(world, Library, RwgMixer.Empty, []);
        Assert.Equal(3, towns.Count);
        var big = towns.Single(t => t.Tiles.Count == 2 && t.SpawnGateway);
        // The crossroads' east, south and west and the gateway's north.
        Assert.Equal(4, big.Exits.Count);
        Assert.Contains(big.Exits, e => e.Tile.Gateway && e.Dir == 0);
        var lone = towns.Single(t => t.Tiles.Count == 1);
        Assert.Equal([1, 3], lone.Exits.Select(e => e.Dir).Order());
        // The Old West town gets one exit, on an outer edge, though its streets don't leave town.
        var west = towns.Single(t => !t.SpawnGateway);
        Assert.Single(west.Exits);
        Assert.True(west.Exits[0].Dir is 0 or 2 || west.Exits[0].Tile.Rect.X0 == 5 * 150 && west.Exits[0].Dir == 3 || west.Exits[0].Tile.Rect.X0 == 6 * 150 && west.Exits[0].Dir == 1);
    }

    [Fact]
    public void Gateway_towns_are_joined_and_every_town_can_be_reached()
    {
        var world = TestWorlds.Flat(Size, water: true);
        Roadside(world, 6, 6);
        Roadside(world, 12, 8);
        Roadside(world, 20, 6);
        Roadside(world, 8, 20);
        var roads = new List<HighwayRoad>();
        var result = Run(world, null, roads);

        Assert.Empty(result.Notes);
        Assert.NotEmpty(roads);
        Assert.All(roads.Where(r => r.Kind != HighwayKind.Country), r => Assert.Equal(RoadType.Asphalt, r.Type));
        Assert.True(Asphalt(world) > 10_000);
        // Every town's tile has a road leading off one of its exits.
        foreach (var (cx, cz) in new[] { (6, 6), (12, 8), (20, 6), (8, 20) })
            Assert.Contains(roads, r => r.Points.Any(p => Math.Abs(p[0] - (cx * 150 + 75)) < 1 && (Math.Abs(p[1] - cz * 150) < 1 || Math.Abs(p[1] - (cz * 150 + 149)) < 1)));
    }

    [Fact]
    public void A_highway_leaves_room_for_its_full_width_beside_a_street_tile()
    {
        const int size = 1024;
        var world = new World { Name = "T", Size = size, Height = new Grid<ushort>(size, size) };
        ushort high = World.MetresToHeight(50), low = World.MetresToHeight(48);
        Array.Fill(world.Height.Data, high);

        PlaceAtGround(world, "rwg_tile_gateway_straight", 220, 110, 50);
        PlaceAtGround(world, "rwg_tile_downtown_straight", 300, 350, 50);
        PlaceAtGround(world, "rwg_tile_downtown_straight", 300, 500, 48);
        PlaceAtGround(world, "rwg_tile_gateway_straight", 220, 740, 50);
        for (int z = 500; z < 650; z++)
            world.Height.Row(z).Slice(300, 150).Fill(low);

        var result = Run(world, new HighwayOptions { Wiggle = 0, JoinUp = false }, []);
        Assert.Single(result.Added, r => r.Kind == HighwayKind.Highway);
        var roads = world.Roads!;
        // A road right beside the tile would lose one shoulder and part of its pavement.
        var roadRow = roads.Row(500)[..300].ToArray();
        Assert.Equal(16, roadRow.Count(r => r == (byte)RoadType.Asphalt));
        Assert.Equal(2, roadRow.Count(r => r == (byte)RoadType.Gravel));
        Assert.InRange(Array.FindLastIndex(roadRow, r => r != 0), 0, 289);
        Assert.Equal(((byte)RoadType.None, low, low), (roads[300, 500], world.Height[300, 500], world.Height[307, 500]));
        Assert.Equal((byte)RoadType.Asphalt, roads[295, 259]);
        Assert.Equal((byte)RoadType.Asphalt, roads[295, 740]);
    }

    [Fact]
    public void A_rounded_highway_leaves_clearance_around_a_street_tile_corner()
    {
        const int size = 1024;
        var world = new World { Name = "T", Size = size, Height = new Grid<ushort>(size, size) };
        Array.Fill(world.Height.Data, World.MetresToHeight(50));
        PlaceAtGround(world, "rwg_tile_gateway_straight", 220, 110, 50);
        PlaceAtGround(world, "rwg_tile_test_block", 300, 350, 50);
        PlaceAtGround(world, "rwg_tile_gateway_straight", 415, 740, 50);

        var result = Run(world, new HighwayOptions { Wiggle = 0, JoinUp = false }, []);
        Assert.Single(result.Added, r => r.Kind == HighwayKind.Highway);
        var roads = world.Roads!;
        Assert.Equal((byte)RoadType.Asphalt, roads[295, 259]);
        Assert.Equal((byte)RoadType.Asphalt, roads[490, 740]);
        // The grading needs a 10 m strip outside the tile free of road paint, including at the bend.
        for (int z = 340; z < 510; z++)
            Assert.True(roads.Row(z)[290..460].IndexOfAnyExcept((byte)RoadType.None) < 0, $"Road too close to tile at Z={z}");
    }

    [Fact]
    public void A_street_tile_across_the_map_edge_gets_a_highway_at_its_inward_exit()
    {
        // An east-west roadside tile with its west half off the map, and a second town to its east (#252).
        var world = TestWorlds.Flat(Size, water: true);
        var info = Library.Find("rwg_tile_gateway_straight")!;
        world.Prefabs.Add(new PrefabInstance
        {
            Name = info.Name,
            Position = new Int3(world.GridToWorld(-75), 40, world.GridToWorld(13 * 150)),
            Rotation = TownGenerator.TileRotation(info, 1),
        });
        Tile(world, "rwg_tile_gateway_straight", 8, 13, 1);
        var roads = new List<HighwayRoad>();

        var result = Run(world, new HighwayOptions { Wiggle = 0 }, roads);

        Assert.Empty(result.Notes);
        // The road meets the edge tile at its east exit, and nothing goes off the map at its west exit.
        Assert.Contains(roads, r => r.Points.Any(p => Math.Abs(p[0] - 74) < 1 && Math.Abs(p[1] - (13 * 150 + 75)) < 1));
        Assert.All(roads, r => Assert.All(r.Points, p => Assert.True(p[0] >= 0, $"a road point ({p[0]}, {p[1]}) is off the map")));
    }

    [Fact]
    public void A_second_road_between_two_towns_is_off_unless_asked_for()
    {
        Assert.False(new HighwayOptions().SecondRoad);
        Assert.True(new HighwayOptions { SecondRoad = true }.Clone().SecondRoad);
    }

    [Fact]
    public void New_settings_wiggle_routes_15_percent_and_allow_120_m_causeways()
    {
        var options = new HighwayOptions();
        Assert.Equal(0.15f, options.Wiggle);
        Assert.Equal(120, options.CausewayMax);
    }

    [Fact]
    public void A_saved_wiggle_and_causeway_load_as_they_were_saved()
    {
        var saved = new HighwayOptions { Wiggle = 0.3f, CausewayMax = 60 };
        var json = System.Text.Json.JsonSerializer.Serialize(saved);
        var loaded = System.Text.Json.JsonSerializer.Deserialize<HighwayOptions>(json)!;
        Assert.Equal(0.3f, loaded.Wiggle);
        Assert.Equal(60, loaded.CausewayMax);
    }

    [Fact]
    public void The_seed_bends_the_routes_and_the_same_seed_repeats()
    {
        List<float[]> Route(int seed)
        {
            var world = TestWorlds.Flat(Size, water: true);
            Roadside(world, 4, 4);
            Roadside(world, 22, 20);
            var roads = new List<HighwayRoad>();
            Run(world, new HighwayOptions { Seed = seed, JoinUp = true }, roads);
            return roads.SelectMany(r => r.Points).ToList();
        }
        var a = Route(1);
        var again = Route(1);
        int first = Enumerable.Range(0, Math.Min(a.Count, again.Count)).FirstOrDefault(i => !a[i].SequenceEqual(again[i]), -1);
        Assert.True(first < 0 && a.Count == again.Count, $"counts {a.Count} {again.Count}, first difference at {first}: " +
            (first >= 0 ? $"{a[first][0]},{a[first][1]} vs {again[first][0]},{again[first][1]}" : ""));
        Assert.NotEqual(a, Route(2), (p, q) => p.SequenceEqual(q));
    }

    [Fact]
    public void A_rerun_and_undo_put_the_ground_and_roads_back_exactly()
    {
        var world = TestWorlds.Flat(Size, water: true);
        // Rolling ground, so grading changes heights.
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                world.Height[x, z] = TerrainBrush.ToRaw(40 + 6 * MathF.Sin(x / 300f) * MathF.Cos(z / 250f));
        Roadside(world, 5, 5);
        Roadside(world, 20, 18);
        Roadside(world, 6, 21);
        var ground = (ushort[])world.Height.Data.Clone();
        var roads = new List<HighwayRoad>();
        var session = new EditSession("Highways", world);
        Run(world, null, roads, session);
        Assert.NotEqual(ground, world.Height.Data);
        Assert.All(roads, r => Assert.NotEmpty(r.Ground));

        var step = session.ToStep();
        step.Swap();
        Assert.Equal(ground, world.Height.Data);
        Assert.Empty(roads);
        step.Swap();
        Assert.NotEmpty(roads);

        HighwayStage.TakeDown(world, roads, new EditSession("Down", world));
        Assert.Empty(roads);
        Assert.Equal(ground, world.Height.Data);
        Assert.Equal(0, Asphalt(world));
    }

    [Fact]
    public void Removing_highways_after_heightmap_import_keeps_the_imported_ground_and_clears_paint()
    {
        var world = TestWorlds.Flat(2048, water: true, roads: true);
        Roadside(world, 3, 3);
        Roadside(world, 8, 5);
        var settings = new GeneratorSettings();
        settings.Done.Add(GeneratorStage.Highways);
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        Assert.True(edits.Run(world, "Highways", s => Run(world, new HighwayOptions { Wiggle = 0 }, settings.PlacedRoads, s)));
        Assert.True(Asphalt(world) > 0);

        var imported = TestWorlds.Flat(world.Size, metres: 51).Height;
        Assert.True(edits.Run(world, "Import Heightmap", s => HeightmapFile.ApplyImported(world, imported, settings, PrefabLibrary.Empty, s)));
        Assert.NotEmpty(settings.PlacedRoads);
        Assert.Equal(StageMark.Done, GeneratorPlan.Mark(settings, GeneratorStage.Highways));
        Assert.True(edits.Run(world, "Remove highways", s => HighwayStage.TakeDown(world, settings.PlacedRoads, s)));
        Assert.Equal(imported.Data, world.Height.Data);
        Assert.Equal(0, Asphalt(world));

        Assert.NotNull(undo.Undo()); // Remove highways
        Assert.NotNull(undo.Undo()); // Import Heightmap
        Assert.True(edits.Run(world, "Remove highways", s => HighwayStage.TakeDown(world, settings.PlacedRoads, s)));
        Assert.All(world.Height.Data, height => Assert.Equal(TerrainBrush.ToRaw(40), height));
        Assert.Equal(0, Asphalt(world));
    }

    [Fact]
    public void A_highway_from_a_raised_street_tile_has_no_step_across_it()
    {
        // The tiles' ground is 11 m above the land: each highway runs down from its exit and turns on the slope (#312).
        var world = TestWorlds.Flat(Size, water: true);
        Roadside(world, 6, 6);
        Roadside(world, 12, 8);
        Assert.Equal(51, Library.Find("rwg_tile_gateway_straight")!.RoadLevelAbove(world.Prefabs[0].Position.Y));
        var ground = (ushort[])world.Height.Data.Clone();
        var roads = new List<HighwayRoad>();
        Run(world, new HighwayOptions { Wiggle = 0 }, roads);
        Assert.NotEmpty(roads);

        // Neighbouring road pixels outside the tiles are no more than half a block apart: in the game a one-block step
        // still shows as a ridge.
        var tiles = world.Prefabs.Select(p => PrefabPlacer.Footprint(world, p, Library)).ToList();
        bool Open(int x, int z) => world.Roads![x, z] != (byte)RoadType.None && !tiles.Exists(t => t.Contains(x, z));
        float worst = 0;
        for (int z = 0; z < Size - 1; z++)
            for (int x = 0; x < Size - 1; x++)
            {
                if (!Open(x, z)) continue;
                float h = World.HeightToMetres(world.Height[x, z]);
                if (Open(x + 1, z)) worst = Math.Max(worst, MathF.Abs(h - World.HeightToMetres(world.Height[x + 1, z])));
                if (Open(x, z + 1)) worst = Math.Max(worst, MathF.Abs(h - World.HeightToMetres(world.Height[x, z + 1])));
            }
        Assert.InRange(worst, 0, 0.5f);

        // The ramps are part of each road's record, so taking the roads down puts the land back.
        HighwayStage.TakeDown(world, roads, new EditSession("Down", world));
        Assert.Equal(ground, world.Height.Data);
    }

    [Fact]
    public void Easing_leaves_the_steps_of_a_road_further_off_as_they_were()
    {
        // The new road runs east along z = 100 and has a 1.5 m step at x = 250. Another road 25 m to the north, inside the
        // same 32 m squares the new road touches, has its own step at x = 260 (#312).
        const int size = 512;
        var world = new World { Name = "T", Size = size, Height = new Grid<ushort>(size, size), Roads = new Grid<byte>(size, size) };
        Array.Fill(world.Height.Data, TerrainBrush.ToRaw(40));
        foreach (var (z0, z1, stepAt) in new[] { (91, 110, 250), (125, 135, 260) })
            for (int z = z0; z < z1; z++)
                for (int x = 50; x < 450; x++)
                {
                    world.Roads[x, z] = (byte)RoadType.Asphalt;
                    world.Height[x, z] = TerrainBrush.ToRaw(x < stepAt ? 40 : 41.5f);
                }
        var other = Enumerable.Range(125, 10).Select(z => world.Height.Row(z).ToArray()).ToList();

        RoadSteps.Ease(world, [new Vector2(50, 100.5f), new Vector2(450, 100.5f)], HighwayStage.HighwayRadius, PrefabLibrary.Empty, new EditSession("Ease", world));

        // The new road's step is now a ramp...
        for (int x = 240; x < 260; x++)
            Assert.InRange(MathF.Abs(World.HeightToMetres(world.Height[x + 1, 100]) - World.HeightToMetres(world.Height[x, 100])), 0, 0.5f);
        // ...and the other road keeps its ground.
        for (int z = 125; z < 135; z++)
            Assert.Equal(other[z - 125], world.Height.Row(z).ToArray());
    }

    [Fact]
    public void Easing_fades_back_into_the_ground_round_it()
    {
        // A road along z = 100 with a 3 m step at x = 250, and a bank north of it rising 6 m to a higher road. The bank
        // lifts the mean ground next to the road's edge, so easing that stopped short would leave a new step (#312).
        const int size = 512;
        var world = new World { Name = "T", Size = size, Height = new Grid<ushort>(size, size), Roads = new Grid<byte>(size, size) };
        for (int z = 0; z < size; z++)
            for (int x = 0; x < size; x++)
            {
                float road = x < 250 ? 40 : 43;
                world.Height[x, z] = TerrainBrush.ToRaw(z < 110 ? road : z < 118 ? road + (46 - road) * (z - 109) / 9f : 46);
                if (z is >= 91 and < 110 or >= 118 and < 128 && x is >= 50 and < 450) world.Roads[x, z] = (byte)RoadType.Asphalt;
            }

        RoadSteps.Ease(world, [new Vector2(50, 100.5f), new Vector2(450, 100.5f)], HighwayStage.HighwayRadius, PrefabLibrary.Empty, new EditSession("Ease", world));

        float worst = 0;
        for (int z = 91; z < 110; z++)
            for (int x = 50; x < 449; x++)
            {
                float h = World.HeightToMetres(world.Height[x, z]);
                worst = Math.Max(worst, MathF.Abs(World.HeightToMetres(world.Height[x + 1, z]) - h));
                if (z < 109) worst = Math.Max(worst, MathF.Abs(World.HeightToMetres(world.Height[x, z + 1]) - h));
            }
        Assert.InRange(worst, 0, 0.5f);
    }

    [Fact]
    public void Take_down_restores_every_cell_of_a_wide_bank()
    {
        const int size = 1024, centre = 675, acrossOldCapture = 704;
        var world = new World
        {
            Name = "Banks", Size = size, Height = new Grid<ushort>(size, size), Roads = new Grid<byte>(size, size),
        };
        for (int z = 0; z < size; z++)
            world.Height.Row(z).Fill(TerrainBrush.ToRaw(60 + Math.Clamp((z - centre) * 0.75f, -14, 14)));
        Tile(world, "rwg_tile_gateway_straight", 1, 4, 1);
        Tile(world, "rwg_tile_gateway_straight", 5, 4, 1);
        world.Roads[20, 20] = (byte)RoadType.Gravel;
        var groundBefore = (ushort[])world.Height.Data.Clone();
        var roadsBefore = (byte[])world.Roads.Data.Clone();
        var roads = new List<HighwayRoad>();

        Run(world, new HighwayOptions { Wiggle = 0, JoinUp = false }, roads);
        Assert.Single(roads);
        Assert.False(world.Height.Row(acrossOldCapture).SequenceEqual(groundBefore.AsSpan(acrossOldCapture * size, size)));
        Assert.True(Asphalt(world) > 0);

        HighwayStage.TakeDown(world, roads, new EditSession("Down", world));
        Assert.Empty(roads);
        Assert.Equal(groundBefore, world.Height.Data);
        Assert.Equal(roadsBefore, world.Roads.Data);
    }

    /// <summary>Two towns either side of a north-south strip of water <paramref name="width"/> m wide, the full height of the map.</summary>
    private static World Across(int width)
    {
        var world = TestWorlds.Flat(Size, water: true);
        int x0 = Size / 2 - width / 2;
        for (int z = 0; z < Size; z++)
            for (int x = x0; x < x0 + width; x++)
            {
                world.Height[x, z] = TerrainBrush.ToRaw(25);
                world.Water![x, z] = 30;
            }
        Tile(world, "rwg_tile_gateway_straight", 8, 13, 1);
        Tile(world, "rwg_tile_gateway_straight", 18, 13, 1);
        return world;
    }

    /// <summary>Checks seeded highways and country roads over rolling ground, a river and an earlier road, with their ground data.</summary>
    [Fact]
    public void A_seeded_highway_run_gives_the_same_world_and_records()
    {
        var world = TestWorlds.Flat(Size, water: true);
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                world.Height[x, z] = TerrainBrush.ToRaw(40 + 6 * MathF.Sin(x / 300f) * MathF.Cos(z / 250f));
        // A river 40 m wide down the middle, crossed on causeways.
        for (int z = 0; z < Size; z++)
            for (int x = Size / 2 - 20; x < Size / 2 + 20; x++)
            {
                world.Height[x, z] = TerrainBrush.ToRaw(25);
                world.Water![x, z] = 30;
            }
        var edits = new EditRunner(new UndoStack());
        // An earlier gravel road in the south-west that the new roads can share.
        Assert.True(edits.Run(world, "Draw road", session => RoadOp.Draw(world,
            new RoadPath([new Vector2(300, 600), new Vector2(1700, 900)], RoadType.Gravel, 4), session)));
        Roadside(world, 5, 5);
        Roadside(world, 20, 6);
        Roadside(world, 6, 20);
        Roadside(world, 21, 19);
        Tile(world, "rwg_tile_oldwest_straight", 13, 24, 0);
        var roads = new List<HighwayRoad>();
        HighwayResult? result = null;
        Assert.True(edits.Run(world, "Generate highways", session =>
            result = Run(world, new HighwayOptions { Seed = 11 }, roads, session)));

        Assert.Contains(roads, r => r.Kind == HighwayKind.Country);
        Assert.Contains(Enumerable.Range(0, Size), z => world.Roads![Size / 2, z] == (byte)RoadType.Asphalt);
        var records = roads.Select(road =>
        {
            var record = road.Clone();
            record.Ground = SeededFingerprint.UnpackGround(road.Ground);
            return record;
        });
        SeededFingerprint.Check(GeneratorStage.Highways,
            ("heights", SeededFingerprint.Raster(world.Height), "B34C61778610C46F8B2F52D2265860B7E3E9A12C43FA21AAF9626D9EA1779289"),
            ("roads", SeededFingerprint.Raster(world.Roads!), "F94D3B6F6B8E87F25E1108C4A00755484ACD480F7568B6A360A47A9E2F9CA9E1"),
            ("water", SeededFingerprint.Raster(world.Water!), "C5E869C8F938FA53ABA0AD6EFD7AEE67EFE80B1068E0A5A998C84B7D9CBC53E5"),
            ("highway records", SeededFingerprint.Record(records), "6F74312FC2E5B903D62890BFA59432BE65BC398E80C85965A7C4A0F089D7A2D0"),
            ("notes", SeededFingerprint.Record(result!.Notes), "4F53CDA18C2BAA0C0354BB5F9A3ECBE5ED12AB4D8E11BA873C2F11161202B945"));
    }

    [Fact]
    public void A_highway_crosses_a_river_on_a_causeway_but_not_wide_water()
    {
        var river = Across(40);
        var roads = new List<HighwayRoad>();
        var result = Run(river, null, roads);
        Assert.Empty(result.Notes);
        Assert.NotEmpty(roads);
        // On the causeway the road stands at least 1 m over the water.
        int mid = Size / 2;
        var onRoad = Enumerable.Range(0, Size).Where(z => river.Roads![mid, z] == (byte)RoadType.Asphalt).ToList();
        Assert.NotEmpty(onRoad);
        Assert.All(onRoad, z => Assert.True(World.HeightToMetres(river.Height[mid, z]) >= 30.9f));

        var lake = Across(400);
        var none = new List<HighwayRoad>();
        var cut = Run(lake, null, none);
        Assert.Contains(cut.Notes, n => n.Contains("groups"));
        Assert.Equal(0, Enumerable.Range(0, Size).Count(z => lake.Roads?[Size / 2, z] is (byte)RoadType.Asphalt));
    }

    [Fact]
    public void A_highway_that_crosses_a_causeway_road_meets_it_at_its_height()
    {
        // An earlier road runs down the middle of the strip on a causeway 4 m over the water, carried between banks higher
        // than that; the new highway crosses it.
        var world = Across(100);
        world.Roads = new Grid<byte>(Size, Size);
        const int causeway = Size / 2, half = 8;
        for (int z = 0; z < Size; z++)
            for (int x = causeway - half; x <= causeway + half; x++)
            {
                world.Height[x, z] = TerrainBrush.ToRaw(34);
                world.Roads[x, z] = (byte)RoadType.Asphalt;
            }
        var roads = new List<HighwayRoad>();

        var result = Run(world, new HighwayOptions { Wiggle = 0, JoinUp = false }, roads);

        Assert.Empty(result.Notes);
        Assert.Single(roads);
        // The causeway's pavement keeps its height under and beside the new highway (#313).
        for (int z = 0; z < Size; z++)
            for (int x = causeway - half; x <= causeway + half; x++)
                Assert.Equal(TerrainBrush.ToRaw(34), world.Height[x, z]);
        // The highway eases down to the causeway: no wall where the two pavements meet.
        int crossing = Enumerable.Range(0, Size).First(z => world.Roads[causeway - half - 1, z] == (byte)RoadType.Asphalt);
        Assert.InRange(MaxRoadStep(world, new GridRect(causeway - 60, crossing - 40, causeway + 60, crossing + 60)), 0, 0.3f);
    }

    [Fact]
    public void A_highway_profile_keeps_earlier_pavement_at_its_height()
    {
        const int size = 512;
        var world = new World { Name = "Crossing", Size = size, Height = new Grid<ushort>(size, size), Roads = new Grid<byte>(size, size) };
        Array.Fill(world.Height.Data, TerrainBrush.ToRaw(40));
        for (int z = 248; z <= 264; z++)
        {
            world.Height.Row(z).Fill(TerrainBrush.ToRaw(44));
            world.Roads.Row(z).Fill((byte)RoadType.Asphalt);
        }
        var grid = new HighwayStage.PathGrid(world, Library, new HighwayOptions());
        var line = RoadOp.Centreline([new(256, 40), new(256, 470)], 0);

        var profile = HighwayStage.RwgProfile(world, line, country: false, grid);

        var onPavement = Enumerable.Range(0, line.Count).Where(i => line[i].Y is >= 248 and < 265).ToList();
        Assert.NotEmpty(onPavement);
        Assert.All(onPavement, i => Assert.Equal(44, profile[i], 0.01f));
    }

    /// <summary>The largest height step, in metres, between two neighbouring road cells inside <paramref name="area"/>.</summary>
    private static float MaxRoadStep(World world, GridRect area)
    {
        float most = 0;
        for (int z = area.Z0; z < area.Z1 - 1; z++)
            for (int x = area.X0; x < area.X1 - 1; x++)
            {
                if (world.Roads![x, z] == 0) continue;
                float here = World.HeightToMetres(world.Height[x, z]);
                if (world.Roads[x + 1, z] != 0) most = Math.Max(most, MathF.Abs(here - World.HeightToMetres(world.Height[x + 1, z])));
                if (world.Roads[x, z + 1] != 0) most = Math.Max(most, MathF.Abs(here - World.HeightToMetres(world.Height[x, z + 1])));
            }
        return most;
    }

    [Fact]
    public void A_town_without_gateways_gets_a_country_road_to_the_nearest_highway()
    {
        var world = TestWorlds.Flat(Size, water: true);
        Roadside(world, 5, 8);
        Roadside(world, 20, 8);
        Tile(world, "rwg_tile_oldwest_straight", 13, 16, 0);
        var roads = new List<HighwayRoad>();
        Run(world, new HighwayOptions { JoinUp = false }, roads);
        // One from each end of its street.
        var country = roads.Where(r => r.Kind == HighwayKind.Country).ToList();
        Assert.Equal(2, country.Count);
        Assert.All(country, r => Assert.Equal((RoadType.Gravel, HighwayStage.CountryRadius), (r.Type, r.Radius)));
    }

    /// <summary>A street tile, as <see cref="Tile"/>, standing on ground at <paramref name="ground"/> m.</summary>
    private static void TileOn(World world, string name, int cx, int cz, int rotations, int ground)
    {
        Tile(world, name, cx, cz, rotations);
        var p = world.Prefabs[^1];
        p.Position = p.Position with { Y = PrefabPlacer.PrefabY(Library.Find(name)!, ground) };
    }

    /// <summary>
    /// A 2 km world at 40 m: two roadside towns in the south, which a highway joins, and in the north an Old West town on
    /// ground at 70 m, with one exit, facing south. <paramref name="mesa"/>: the high ground is a mesa round the town, 500 m
    /// across, with a 1:1 slope on every side. Otherwise it runs the width of the map, its south edge (z = 850 to 880) a 1:1
    /// slope, but east of x = 1300 it falls at 1:10 to the plain, so a flatter way down goes round.
    /// </summary>
    private static World Upland(bool mesa)
    {
        const int size = 2048;
        var world = new World { Name = "T", Size = size, Height = new Grid<ushort>(size, size), Water = new Grid<byte>(size, size) };
        for (int z = 0; z < size; z++)
            for (int x = 0; x < size; x++)
            {
                float ground;
                if (mesa) ground = Math.Clamp(320 - Math.Max(Math.Abs(x - 975), Math.Abs(z - 1125)), 40, 70);
                else
                {
                    float top = x < 1300 ? 70 : Math.Max(40, 70 - (x - 1300) / 10f);
                    ground = 40 + (top - 40) * Math.Clamp((z - 850) / 30f, 0, 1);
                }
                world.Height[x, z] = TerrainBrush.ToRaw(ground);
            }
        TileOn(world, "rwg_tile_gateway_straight", 2, 3, 0, 40);
        TileOn(world, "rwg_tile_gateway_straight", 10, 3, 0, 40);
        TileOn(world, "rwg_tile_oldwest_cap", 6, 7, 0, 70);
        return world;
    }

    /// <summary>The steepest grade of the ground along a road's centreline, over each stretch of 8 m or more.</summary>
    private static float SteepestGrade(World world, HighwayRoad road)
    {
        List<Vector2> points = [.. road.Points.Select(p => new Vector2(p[0], p[1]))];
        // A piece cut to meet a road keeps its drawn centreline (points about 4 m apart); a whole route keeps its control points.
        var line = points.Zip(points.Skip(1)).All(s => Vector2.Distance(s.First, s.Second) < 6)
            ? points
            : RoadOp.Centreline(points, RoadOp.CornerRounding(road.Type));
        float Ground(Vector2 p) => World.HeightToMetres(world.Height[(int)p.X, (int)p.Y]);
        var along = new float[line.Count];
        for (int i = 1; i < line.Count; i++) along[i] = along[i - 1] + Vector2.Distance(line[i - 1], line[i]);
        float steepest = 0;
        for (int i = 1, j = 0; i < line.Count; i++)
        {
            while (j + 1 < i && along[i] - along[j + 1] >= 8) j++;
            if (along[i] - along[j] >= 8) steepest = Math.Max(steepest, MathF.Abs(Ground(line[i]) - Ground(line[j])) / (along[i] - along[j]));
        }
        return steepest;
    }

    [Fact]
    public void A_country_road_off_a_steep_hill_goes_round_by_the_flatter_way_and_keeps_to_a_drivable_grade()
    {
        // Straight down to the highway is a 30 m drop on a 1:1 slope; round by the ramp in the east it is far gentler (#336).
        var world = Upland(mesa: false);
        var ground = (ushort[])world.Height.Data.Clone();
        var roads = new List<HighwayRoad>();
        var result = Run(world, new HighwayOptions { Wiggle = 0 }, roads);

        Assert.Empty(result.Notes);
        // The town keeps its link: its gravel road ends on the highway.
        var country = Assert.Single(roads, r => r.Kind == HighwayKind.Country);
        Assert.Equal((byte)RoadType.Asphalt, world.Roads![(int)country.Points[^1][0], (int)country.Points[^1][1]]);
        // Nowhere along it is steeper than the cap (1 in 4), with some room for sampling whole metres.
        float steepest = SteepestGrade(world, country);
        Assert.True(steepest <= 0.3f, $"The country road climbs {steepest:0.00} m a metre");

        HighwayStage.TakeDown(world, roads, new EditSession("Down", world));
        Assert.Equal(ground, world.Height.Data);
    }

    [Fact]
    public void A_town_on_a_mesa_with_no_drivable_way_down_still_gets_a_country_road_cut_to_the_cap_and_a_note()
    {
        // No way down keeps to the route search's limits, so the road takes RWG's route down the slope; the cap cuts it in (#336).
        var world = Upland(mesa: true);
        var ground = (ushort[])world.Height.Data.Clone();
        var roads = new List<HighwayRoad>();
        var result = Run(world, new HighwayOptions { Wiggle = 0 }, roads);

        Assert.Equal(["1 country road found no way round steep hills, so it goes over them, cut and filled to 1 in 4 where the ground allows."],
            result.Notes);
        var country = Assert.Single(roads, r => r.Kind == HighwayKind.Country);
        Assert.Equal((byte)RoadType.Asphalt, world.Roads![(int)country.Points[^1][0], (int)country.Points[^1][1]]);
        float steepest = SteepestGrade(world, country);
        Assert.True(steepest <= 0.3f, $"The country road climbs {steepest:0.00} m a metre");

        HighwayStage.TakeDown(world, roads, new EditSession("Down", world));
        Assert.Equal(ground, world.Height.Data);
    }

    private const int CoastRoadZ = 555;

    [Fact]
    public void The_search_takes_a_short_turn_to_follow_an_existing_road()
    {
        const int size = 1280;
        var world = new World { Name = "Coast", Size = size, Height = new Grid<ushort>(size, size), Roads = new Grid<byte>(size, size) };
        Array.Fill(world.Height.Data, World.MetresToHeight(40));
        for (int z = 551; z < 560; z++)
            world.Roads.Row(z).Slice(290, 630).Fill((byte)RoadType.Asphalt);
        var grid = new HighwayStage.PathGrid(world, Library, new HighwayOptions { Wiggle = 0 });

        var route = HighwayStage.FindPath(grid, grid.CellOf(new(265, 535)), [grid.CellOf(new(905, 525))], false);

        Assert.NotNull(route);
        Assert.True(route.Count(p => (grid.Flags[p] & HighwayStage.PathGrid.Road) != 0) >= 55);
    }

    /// <summary>A driveway laid during the wilderness stage is cheap for the next gravel road, as roads in the world are.</summary>
    [Fact]
    public void A_gravel_search_follows_a_road_laid_after_the_grid_was_made()
    {
        const int size = 1280;
        var world = new World { Name = "Flat", Size = size, Height = new Grid<ushort>(size, size), Roads = new Grid<byte>(size, size) };
        Array.Fill(world.Height.Data, World.MetresToHeight(40));
        const int w = size / HighwayStage.Step;
        static int Cell(int x, int z) => x + z * w;
        // A wall across the straight line, with ways of the same length round each end. The laid road takes one of
        // them, so only its discount decides which way the search goes.
        var Laid = (int side) => Enumerable.Range(0, 22).Select(i => Cell(20 + i, 50 + side * i))
            .Concat(Enumerable.Range(42, 17).Select(x => Cell(x, 50 + side * 21)))
            .Concat(Enumerable.Range(0, 22).Select(i => Cell(59 + i, 50 + side * (21 - i))))
            .ToList();

        foreach (int side in new[] { 1, -1 })
        {
            var grid = new HighwayStage.PathGrid(world, Library, new HighwayOptions { Wiggle = 0 });
            Assert.Equal(w, grid.Width);
            for (int z = 30; z <= 70; z++) grid.Flags[Cell(50, z)] |= HighwayStage.PathGrid.Blocked;
            var laid = Laid(side);
            grid.MarkLaidRoad(laid);

            var route = HighwayStage.FindPath(grid, Cell(20, 50), [Cell(80, 50)], country: true);

            Assert.NotNull(route);
            Assert.True(route.Count(laid.Contains) >= 40, $"side {side}: {route.Count(laid.Contains)} of {route.Count} cells on the laid road");
        }
    }

    private static World CoastWithRoad(bool thirdTown = false)
    {
        const int size = 2048;
        var world = new World
        {
            Name = "Coast", Size = size, Height = new Grid<ushort>(size, size),
            Water = new Grid<byte>(size, size), Roads = new Grid<byte>(size, size),
        };
        Array.Fill(world.Height.Data, World.MetresToHeight(40));
        for (int z = 0; z < size; z++)
        {
            if (z >= 475 && z < 575) continue;
            world.Height.Row(z).Slice(380, 1280).Fill(World.MetresToHeight(z < 475 ? 25 : 85));
            if (z < 475) world.Water.Row(z).Slice(380, 1280).Fill(30);
        }
        for (int z = CoastRoadZ - 8; z <= CoastRoadZ + 8; z++)
        {
            world.Height.Row(z).Slice(410, 1220).Fill(World.MetresToHeight(44.25f));
            world.Roads.Row(z).Slice(410, 1220).Fill((byte)RoadType.Asphalt);
        }
        Tile(world, "rwg_tile_gateway_straight", 1, 3, 1);
        Tile(world, "rwg_tile_gateway_straight", 12, 3, 1);
        if (thirdTown) Roadside(world, 1, 1);
        return world;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.3f)]
    public void Coastal_towns_share_one_road_through_the_narrow_strip(float wiggle)
    {
        const int size = 2048;
        var world = new World { Name = "Coast", Size = size, Height = new Grid<ushort>(size, size), Water = new Grid<byte>(size, size) };
        Array.Fill(world.Height.Data, World.MetresToHeight(40));
        for (int z = 0; z < size; z++)
        {
            if (z >= 555 && z < 605) continue;
            world.Height.Row(z).Slice(380, 1280).Fill(World.MetresToHeight(z < 555 ? 25 : 85));
            if (z < 555) world.Water.Row(z).Slice(380, 1280).Fill(30);
        }
        // Two towns each have a north and a south gateway facing the strip. Both links must use the strip.
        foreach (int x in new[] { 1, 12 })
            foreach (int z in new[] { 3, 4 })
                Tile(world, "rwg_tile_gateway_straight", x, z, 1);
        Tile(world, "rwg_tile_oldwest_straight", 1, 1, 0);
        var result = Run(world, new HighwayOptions { Seed = 46949, Wiggle = wiggle, SecondRoad = true, CausewayMax = 0 }, []);

        Assert.Empty(result.Notes);
        Assert.All(new[] { (299, 525), (299, 675), (1800, 525), (1800, 675) }, end =>
            Assert.Contains(result.Added, p => p.Kind == HighwayKind.Highway && (AtEnd(p.Points[0], end) || AtEnd(p.Points[^1], end))));
        int parallel = 0;
        for (int x = 430; x < 1610; x++)
        {
            int bands = 0;
            bool paved = false;
            for (int z = 545; z <= 615; z++)
            {
                bool asphalt = world.Roads![x, z] == (byte)RoadType.Asphalt;
                if (asphalt && !paved) bands++;
                paved = asphalt;
            }
            Assert.True(bands > 0, $"No paved route crosses the strip at X={x}.");
            parallel = bands > 1 ? parallel + 1 : 0;
            Assert.True(parallel <= 100, $"Two paved routes continue beside each other at X={x}.");
        }

        static bool AtEnd(float[] point, (int X, int Z) end) => point[0] == end.X && point[1] == end.Z;
    }

    [Fact]
    public void Highway_pieces_meet_existing_pavement_at_its_original_height()
    {
        var world = CoastWithRoad();
        var result = Run(world, new HighwayOptions { Wiggle = 0 }, []);

        var pieces = result.Added.Where(r => r.Kind == HighwayKind.Highway).ToList();
        Assert.Equal(2, pieces.Count);
        var ends = pieces.SelectMany(p => new[] { p.Points[0], p.Points[^1] }).ToList();
        var junctions = ends.Where(p => Math.Abs(p[1] - CoastRoadZ) <= 8 && p[0] is >= 410 and < 1630).ToList();
        Assert.Equal(2, junctions.Count);
        ushort pavement = World.MetresToHeight(44.25f);
        for (int z = CoastRoadZ - 8; z <= CoastRoadZ + 8; z++)
            for (int x = 410; x < 1630; x++)
                Assert.Equal(((byte)RoadType.Asphalt, pavement), (world.Roads![x, z], world.Height[x, z]));
        Assert.Contains(1799 + 525 * world.Size, ConnectedPaint(world, (300, 525)));
    }

    [Fact]
    public void Asphalt_continues_across_the_existing_gravel_shoulder_at_both_junctions()
    {
        var world = CoastWithRoad();
        int shoulder = CoastRoadZ - 8;
        world.Roads!.Row(shoulder).Slice(410, 1220).Fill((byte)RoadType.Gravel);
        var result = Run(world, new HighwayOptions { Wiggle = 0 }, []);

        var junctions = result.Added.Where(p => p.Kind == HighwayKind.Highway)
            .SelectMany(p => new[] { p.Points[0], p.Points[^1] })
            .Where(p => Math.Abs(p[1] - CoastRoadZ) <= 8 && p[0] is >= 410 and < 1630).ToList();
        Assert.Equal(2, junctions.Count);
        foreach (var point in junctions)
        {
            int x = (int)point[0];
            Assert.Contains(Enumerable.Range(Math.Max(410, x - 5), 9),
                i => i < 1630 && world.Roads[i, shoulder] == (byte)RoadType.Asphalt);
        }
        Assert.Equal((byte)RoadType.Gravel, world.Roads[1000, shoulder]);
        Assert.All(world.Height.Row(shoulder).Slice(410, 1220).ToArray(), h => Assert.Equal(World.MetresToHeight(44.25f), h));
    }

    [Fact]
    public void A_highway_ends_at_the_first_crossing_when_the_roads_already_meet()
    {
        var (grid, exit) = JunctionGrid();
        grid.IndexRoad(RoadOp.Centreline([new(255, 135), new(255, 255), new(385, 255)], 0));
        var approach = RoadOp.Centreline([new(175, 185), new(335, 185), new(335, 255)], 0);

        var trimmed = HighwayStage.TrimRoadPiece(grid, approach, exit, null, country: false, joinsStart: false, joinsEnd: true);

        Assert.NotNull(trimmed);
        Assert.Equal(approach[0], trimmed[0]);
        Assert.Equal(255, trimmed[^1].X);
        Assert.InRange(trimmed[^1].Y, 175, 195);
        Assert.All(trimmed, point => Assert.True(point.X <= 263));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_short_connector_is_needed_only_when_the_existing_roads_do_not_meet_nearby(bool connected)
    {
        var (grid, exit) = JunctionGrid();
        grid.IndexRoad(RoadOp.Centreline([new(255, 135), new(255, 255)], 0));
        grid.IndexRoad(RoadOp.Centreline([new(connected ? 255 : 300, 255), new(385, 255)], 0));
        var connector = RoadOp.Centreline([new(255, 185), new(295, 205), new(335, 255)], 0);

        var trimmed = HighwayStage.TrimRoadPiece(grid, connector, exit, null, country: false, joinsStart: true, joinsEnd: true);

        if (connected) Assert.Null(trimmed);
        else
        {
            Assert.NotNull(trimmed);
            Assert.Equal(connector[0].X, trimmed[0].X);
            Assert.Equal(connector[^1].Y, trimmed[^1].Y);
        }
    }

    [Fact]
    public void An_exit_with_a_connected_approach_does_not_get_a_second_stub()
    {
        var (grid, exit) = JunctionGrid();
        grid.ProtectStreet(exit.Tile.Rect);
        grid.Flags[grid.CellOf(exit.Point)] |= HighwayStage.PathGrid.Blocked;
        grid.IndexRoad(RoadOp.Centreline([exit.Point, new(265, 185)], 0));
        var approach = RoadOp.Centreline([exit.Point, new(205, 185)], 0);

        Assert.Null(HighwayStage.TrimRoadPiece(grid, approach, exit, null, country: false, joinsStart: false, joinsEnd: true));
    }

    /// <summary>A grid with a wall at x cell 60, open at its south end, and a walled-in cell at (100, 100).</summary>
    private static HighwayStage.PathGrid WalledGrid()
    {
        const int size = 1280;
        var world = new World { Name = "Walls", Size = size, Height = new Grid<ushort>(size, size) };
        Array.Fill(world.Height.Data, World.MetresToHeight(40));
        var grid = new HighwayStage.PathGrid(world, Library, new HighwayOptions());
        for (int z = 20; z < grid.Width; z++) grid.Flags[60 + z * grid.Width] |= HighwayStage.PathGrid.Blocked;
        for (int z = 99; z <= 101; z++)
            for (int x = 99; x <= 101; x++)
                if ((x, z) != (100, 100)) grid.Flags[x + z * grid.Width] |= HighwayStage.PathGrid.Blocked;
        return grid;
    }

    private static List<int>? Search(HighwayStage.PathGrid grid, (int X, int Z) from, params (int X, int Z)[] to) =>
        HighwayStage.FindPath(grid, from.X + from.Z * grid.Width, [.. to.Select(c => c.X + c.Z * grid.Width)], country: false);

    [Fact]
    public void Route_search_buffers_are_released_with_their_grid()
    {
        var buffers = SearchAndDropGrid();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(buffers.IsAlive);

        // Not inlined, so no local of this test keeps the grid.
        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference SearchAndDropGrid()
        {
            var grid = WalledGrid();
            Assert.NotNull(Search(grid, (20, 60), (90, 60)));
            return new WeakReference(Assert.Single(grid.SpareBuffers));
        }
    }

    [Fact]
    public void Route_searches_on_one_grid_reuse_the_buffers_and_find_the_same_paths_as_on_a_new_grid()
    {
        var grid = WalledGrid();
        Assert.NotNull(Search(grid, (90, 90), (20, 30)));
        var buffers = Assert.Single(grid.SpareBuffers);
        Assert.Null(Search(grid, (20, 60), (100, 100)));
        Assert.NotNull(Search(grid, (90, 60), (30, 110), (20, 10)));

        var route = Search(grid, (20, 60), (90, 60));

        Assert.NotNull(route);
        Assert.Equal(Search(WalledGrid(), (20, 60), (90, 60)), route);
        Assert.Same(buffers, Assert.Single(grid.SpareBuffers));
    }

    [Fact]
    public void A_failed_route_search_gives_its_buffers_back()
    {
        var grid = WalledGrid();

        Assert.Throws<IndexOutOfRangeException>(() => HighwayStage.FindPath(grid, 20 + 60 * grid.Width, new BadGoals(), country: false));

        Assert.Single(grid.SpareBuffers);
    }

    /// <summary>Goals that can't be read, so a search fails after it has taken its buffers.</summary>
    private sealed class BadGoals : IReadOnlyList<int>
    {
        public int Count => 1;
        public int this[int index] => throw new IndexOutOfRangeException();
        public IEnumerator<int> GetEnumerator() => throw new IndexOutOfRangeException();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public void A_disposed_grid_drops_its_route_search_buffers_and_can_still_finish_a_search()
    {
        var grid = WalledGrid();
        var before = Search(grid, (20, 60), (90, 60));
        var inUse = grid.RentBuffers();
        Assert.NotNull(Search(grid, (20, 60), (90, 60)));
        Assert.Single(grid.SpareBuffers);

        grid.Dispose();
        Assert.Empty(grid.SpareBuffers);
        grid.ReturnBuffers(inUse);

        Assert.Empty(grid.SpareBuffers);
        Assert.Equal(before, Search(grid, (20, 60), (90, 60)));
        Assert.Empty(grid.SpareBuffers);
    }

    private static (HighwayStage.PathGrid Grid, HighwayStage.Exit Exit) JunctionGrid()
    {
        const int size = 512;
        var world = new World { Name = "Junction", Size = size, Height = new Grid<ushort>(size, size) };
        Array.Fill(world.Height.Data, World.MetresToHeight(40));
        return (new HighwayStage.PathGrid(world, Library, new HighwayOptions()),
            new HighwayStage.Exit(new HighwayStage.Tile(new GridRect(0, 110, 150, 260), 2, true), 1));
    }

    [Fact]
    public void A_shared_stretch_connects_the_same_towns_with_one_link_per_pair()
    {
        var world = CoastWithRoad(thirdTown: true);
        var result = Run(world, new HighwayOptions { Wiggle = 0 }, []);

        Assert.Empty(result.Notes);
        Assert.Contains(result.Added, p => p.Kind == HighwayKind.Highway && p.Points[^1][0] is >= 410 and < 1630);
        Assert.Contains(result.Added, p => p.Kind == HighwayKind.Highway && p.Points[0][0] is >= 410 and < 1630);
        var townEnds = result.Added.SelectMany(p => new[] { p.Points[0], p.Points[^1] }).ToList();
        Assert.Single(townEnds, p => p[0] == 1800 && p[1] == 525);
        Assert.Single(townEnds, p => p[0] == 225 && p[1] == 299);
        var connected = ConnectedPaint(world, (300, 525));
        Assert.Contains(1800 + 525 * world.Size, connected);
        Assert.Contains(225 + 299 * world.Size, connected);
    }

    [Fact]
    public void Taking_down_split_highways_restores_every_height_and_road_cell()
    {
        var world = CoastWithRoad();
        var heights = (ushort[])world.Height.Data.Clone();
        var paint = (byte[])world.Roads!.Data.Clone();
        var roads = new List<HighwayRoad>();

        Run(world, new HighwayOptions { Wiggle = 0 }, roads);
        Assert.Equal(2, roads.Count(p => p.Kind == HighwayKind.Highway));
        HighwayStage.TakeDown(world, roads, new EditSession("Remove highways", world));

        Assert.Empty(roads);
        Assert.Equal(heights, world.Height.Data);
        Assert.Equal(paint, world.Roads.Data);
    }

    private static HashSet<int> ConnectedPaint(World world, (int X, int Z) start)
    {
        int size = world.Size, first = start.X + start.Z * size;
        var seen = new HashSet<int> { first };
        var queue = new Queue<int>([first]);
        while (queue.TryDequeue(out int cell))
        {
            int x = cell % size, z = cell / size;
            foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                int nx = x + dx, nz = z + dz;
                if ((uint)nx >= size || (uint)nz >= size) continue;
                int next = nx + nz * size;
                if (world.Roads!.Data[next] != (byte)RoadType.None && seen.Add(next)) queue.Enqueue(next);
            }
        }
        return seen;
    }
}
