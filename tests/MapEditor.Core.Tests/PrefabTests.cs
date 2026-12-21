using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class PrefabTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mapeditor-prefab-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static float H(World w, int x, int z) => World.HeightToMetres(w.Height[x, z]);

    private static PrefabInfo Poi(string name, int sx, int sz, int yOffset = -1, int faceNorth = 0) =>
        new(name, "POIs", new Int3(sx, 20, sz), yOffset, faceNorth, 1, ["rural"], null);

    /// <summary>A 150 m street tile with one 40 x 30 lot in its south-west corner whose street is to the north.</summary>
    private static PrefabInfo Tile(int lotRotations = 0) =>
        new("rwg_tile_residential_straight", "RWGTiles", new Int3(150, 22, 150), -12, 0, 0, ["streettile"], null)
        {
            Markers =
            [
                new PrefabMarker(new Int3(10, 12, 20), new Int3(40, 0, 30), MarkerType.POISpawn, "1", Rotations: lotRotations),
                new PrefabMarker(new Int3(70, 12, 70), new Int3(1, 1, 1), MarkerType.PartSpawn, "light", Part: "part_light"),
            ],
        };

    [Fact]
    public void Library_reads_markers_and_zoning_from_the_sidecar()
    {
        string xml = Path.Combine(_dir, "rwg_tile_downtown_cap.xml");
        File.WriteAllText(xml, """
            <prefab>
              <property name="PrefabSize" value="150, 22, 150" />
              <property name="YOffset" value="-12" />
              <property name="Zoning" value="downtown, commercial" />
              <property name="Tags" value="streettile, rwgonly" />
              <property name="POIMarkerSize" value="25, 0, 25#1, 1, 1" />
              <property name="POIMarkerStart" value="43, 12, 26#68, 18, 58" />
              <property name="POIMarkerGroup" value="1,light1" />
              <property name="POIMarkerTags" value="#" />
              <property name="POIMarkerType" value="POISpawn,PartSpawn" />
              <property name="POIMarkerPartToSpawn" value=",part_trafficlight_single" />
              <property name="POIMarkerPartRotations" value="3,1" />
              <property name="POIMarkerPartSpawnChance" value="1,0.2" />
            </prefab>
            """);
        File.WriteAllText(Path.ChangeExtension(xml, ".tts"), "");

        var info = PrefabLibrary.Load([_dir]).Find("rwg_tile_downtown_cap")!;
        Assert.True(info.IsStreetTile);
        Assert.Equal("downtown", info.District);
        Assert.Equal(["downtown", "commercial"], info.Zoning);
        Assert.Equal(2, info.Markers.Count);
        Assert.Equal(new PrefabMarker(new Int3(43, 12, 26), new Int3(25, 0, 25), MarkerType.POISpawn, "1", "", 3, 1, null), info.Markers[0]);
        Assert.Equal(MarkerType.PartSpawn, info.Markers[1].Type);
        Assert.Equal("part_trafficlight_single", info.Markers[1].Part);
        Assert.Equal(0.2f, info.Markers[1].PartChance);
        Assert.False(info.HasDifficultyTier);
        Assert.Equal(0, info.DifficultyTier);
    }

    [Fact]
    public void Library_knows_a_set_tier_from_a_missing_one()
    {
        foreach (var (name, tier) in new[] { ("tier_zero", "0"), ("tier_three", "3") })
        {
            string xml = Path.Combine(_dir, name + ".xml");
            File.WriteAllText(xml, $"""
                <prefab>
                  <property name="PrefabSize" value="20, 10, 20" />
                  <property name="DifficultyTier" value="{tier}" />
                </prefab>
                """);
            File.WriteAllText(Path.ChangeExtension(xml, ".tts"), "");
        }

        var library = PrefabLibrary.Load([_dir]);
        Assert.True(library.Find("tier_zero")!.HasDifficultyTier);
        Assert.Equal(0, library.Find("tier_zero")!.DifficultyTier);
        Assert.Equal(3, library.Find("tier_three")!.DifficultyTier);
    }

    [Fact]
    public void Library_skips_a_locked_file_and_a_missing_folder_and_counts_them()
    {
        foreach (string name in new[] { "good", "locked" })
        {
            string xml = Path.Combine(_dir, name + ".xml");
            File.WriteAllText(xml, """<prefab><property name="PrefabSize" value="20, 10, 20" /></prefab>""");
            File.WriteAllText(Path.ChangeExtension(xml, ".tts"), "");
        }
        string broken = Path.Combine(_dir, "broken.xml");
        File.WriteAllText(broken, "<prefab>");
        File.WriteAllText(Path.ChangeExtension(broken, ".tts"), "");

        PrefabLibrary library;
        // Another program holding the file open, as a game or editor might.
        using (new FileStream(Path.Combine(_dir, "locked.xml"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            library = PrefabLibrary.Load([Path.Combine(_dir, "gone"), _dir]);

        Assert.NotNull(library.Find("good"));
        Assert.Null(library.Find("locked"));
        // The missing folder, the locked file and the broken one.
        Assert.Equal(3, library.Skipped);
    }

    [Fact]
    public void Markers_turn_counter_clockwise_with_the_prefab()
    {
        // A 1 x 1 marker on the middle of the north edge of a 10 (x) by 20 (z) prefab.
        var info = Poi("p", 10, 20) with { Markers = [new PrefabMarker(new Int3(5, 0, 19), new Int3(1, 0, 1), MarkerType.POISpawn)] };
        // One turn: the prefab is 20 x 10 and north has gone to the west edge.
        Assert.Equal(new Int3(0, 0, 5), info.RotatedMarkers(1)[0].Start);
        // Two turns: the south edge, mirrored.
        Assert.Equal(new Int3(4, 0, 0), info.RotatedMarkers(2)[0].Start);
        Assert.Equal(info.Markers[0], info.RotatedMarkers(4)[0]);
        Assert.Equal(1, info.FrontDirection(1));
    }

    [Fact]
    public void Median_ground_matches_rwg()
    {
        var world = TestWorlds.Flat(1024);
        for (int x = 100; x < 110; x++) world.Height[x, 100] = World.MetresToHeight(49.5f); // rounds up to 50
        // Even count: the two middle values are averaged.
        Assert.Equal(45, PrefabPlacer.MedianGround(world, new GridRect(100, 100, 110, 102)));
        Assert.Equal(40, PrefabPlacer.MedianGround(world, new GridRect(100, 100, 110, 103)));
    }

    [Fact]
    public void Placing_flattens_the_footprint_and_blends_out_over_18_m()
    {
        var world = TestWorlds.Flat(1024);
        var info = Poi("cabin", 20, 20, yOffset: -2);
        // A hill under one corner of the footprint.
        for (int z = 500; z < 512; z++)
            for (int x = 500; x < 512; x++)
                world.Height[x, z] = World.MetresToHeight(52);
        var session = new EditSession("Place");
        var spot = PrefabPlacer.SpotAt(world, PrefabLibrary.Of([info]), info, 510, 510, 0, out var lot);
        Assert.Null(lot);
        Assert.Equal(new PrefabSpot(-12, 39, -12, 0), spot); // median ground 40 + 1 + YOffset -2
        PrefabPlacer.Place(world, info, spot, flatten: true, session);

        Assert.Single(world.Prefabs);
        Assert.Equal(40, H(world, 505, 505), 1);
        Assert.Equal(40, H(world, 519, 519), 1);
        Assert.True(session.HasChanges);
    }

    [Fact]
    public void Flatten_blends_with_a_smoothstep()
    {
        var world = TestWorlds.Flat(1024, 60);
        var session = new EditSession("Flatten");
        PrefabPlacer.Flatten(world, new GridRect(400, 400, 420, 420), 40, 18, session);
        Assert.Equal(40, H(world, 419, 410), 1);
        Assert.Equal(50, H(world, 428, 410), 1); // half way out: smoothstep(0.5) = 0.5
        Assert.Equal(60, H(world, 438, 410), 1);
        Assert.InRange(H(world, 422, 410), 40, 42);
    }

    [Fact]
    public void Placing_and_undoing_restores_the_prefab_list_and_ground()
    {
        var world = TestWorlds.Flat(1024);
        world.Height[300, 300] = World.MetresToHeight(70);
        var info = Poi("cabin", 10, 10);
        var undo = new UndoStack();
        var session = new EditSession("Place");
        PrefabPlacer.Place(world, info, new PrefabSpot(-215, 40, -215, 0), flatten: true, session); // ground 40 + 1 + YOffset -1
        undo.Push(session);
        Assert.Single(world.Prefabs);
        Assert.Equal(40, H(world, 300, 300), 1);

        undo.Undo();
        Assert.Empty(world.Prefabs);
        Assert.Equal(70, H(world, 300, 300), 1);

        undo.Redo();
        Assert.Single(world.Prefabs);
        Assert.Equal("cabin", world.Prefabs[0].Name);
    }

    [Fact]
    public void Undo_restores_a_moved_prefab_to_where_it_was()
    {
        var world = TestWorlds.Flat(1024);
        var info = Poi("cabin", 10, 10);
        var library = PrefabLibrary.Of([info]);
        var prefab = new PrefabInstance { Name = "cabin", Position = new Int3(0, 39, 0) };
        world.Prefabs.Add(prefab);
        var undo = new UndoStack();
        var session = new EditSession("Move");
        PrefabPlacer.Move(world, library, prefab, new PrefabSpot(100, 39, 50, 1), flatten: false, session);
        undo.Push(session);
        Assert.Equal(new Int3(100, 39, 50), world.Prefabs[0].Position);

        undo.Undo();
        Assert.Equal(new Int3(0, 39, 0), world.Prefabs[0].Position);
        Assert.Equal(0, world.Prefabs[0].Rotation);
    }

    [Fact]
    public void Poi_snaps_into_a_street_tile_lot_like_rwg()
    {
        var world = TestWorlds.Flat(1024);
        var tile = Tile(lotRotations: 0);
        var poi = Poi("house", 20, 16, yOffset: -3, faceNorth: 2);
        var library = PrefabLibrary.Of([tile, poi]);
        world.Prefabs.Add(new PrefabInstance { Name = tile.Name, Position = new Int3(-150, 28, -150), Rotation = 0 });

        // Lot at world x -140..-100, z -130..-100. Cursor in the lot.
        var spot = PrefabPlacer.SpotAt(world, library, poi, -120 + 512, -115 + 512, 0, out var lot);
        Assert.NotNull(lot);
        Assert.True(lot.Fits);
        // Rotation = tile 0 + face north 2 + lot 0; centred in x, pushed to the lot's north side.
        Assert.Equal(new PrefabSpot(-140 + 20 - 10, 28 + 12 - 3, -130 + 30 - 16, 2), spot);
        Assert.DoesNotContain(PrefabPlacer.Check(world, library, poi, spot, snappedToLot: true), p => p.StartsWith("overlaps"));
    }

    [Fact]
    public void A_poi_turned_in_a_lot_stays_in_the_lot_against_its_street_side()
    {
        var world = TestWorlds.Flat(1024);
        var tile = Tile(lotRotations: 0);
        var poi = Poi("house", 20, 16, yOffset: -3, faceNorth: 2);
        var library = PrefabLibrary.Of([tile, poi]);
        world.Prefabs.Add(new PrefabInstance { Name = tile.Name, Position = new Int3(-150, 28, -150), Rotation = 0 });

        // One quarter turn from facing the street (#37): 16 x 20 now, still centred in x and against the north side.
        var spot = PrefabPlacer.SpotAt(world, library, poi, -120 + 512, -115 + 512, 0, out var lot, lotTurns: 1);
        Assert.True(lot!.Fits);
        Assert.Equal(new PrefabSpot(-140 + 20 - 8, 28 + 12 - 3, -130 + 30 - 20, 3), spot);

        // Two quarter turns: back to 20 x 16, facing away from the street.
        spot = PrefabPlacer.SpotAt(world, library, poi, -120 + 512, -115 + 512, 0, out lot, lotTurns: 2);
        Assert.True(lot!.Fits);
        Assert.Equal(new PrefabSpot(-140 + 20 - 10, 28 + 12 - 3, -130 + 30 - 16, 0), spot);
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(1, 0, 0)]
    [InlineData(2, 0, 0)]
    [InlineData(3, 0, 0)]
    [InlineData(0, 1, 0)]
    [InlineData(1, 1, 0)]
    [InlineData(2, 1, 0)]
    [InlineData(3, 1, 0)]
    [InlineData(0, 2, 0)]
    [InlineData(1, 2, 0)]
    [InlineData(2, 2, 0)]
    [InlineData(3, 2, 0)]
    [InlineData(0, 3, 0)]
    [InlineData(1, 3, 0)]
    [InlineData(2, 3, 0)]
    [InlineData(3, 3, 0)]
    [InlineData(1, 0, 1)]
    [InlineData(2, 0, 3)]
    [InlineData(2, 3, 1)]
    public void A_small_poi_stands_at_the_street_side_of_a_lot_on_a_turned_tile(int tileRotation, int lotRotations, int turns)
    {
        var world = TestWorlds.Flat(1024);
        var tile = Tile(lotRotations);
        var poi = Poi("house", 20, 16, yOffset: -3, faceNorth: 2);
        var library = PrefabLibrary.Of([tile, poi]);
        world.Prefabs.Add(new PrefabInstance { Name = tile.Name, Position = new Int3(-150, 28, -150), Rotation = tileRotation });
        var m = tile.RotatedMarkers(tileRotation).Single(k => k.Type == MarkerType.POISpawn);
        int lx = -150 + m.Start.X, lz = -150 + m.Start.Z;

        var lot = PrefabPlacer.FindLot(world, library, poi, lx + m.Size.X / 2f + 512, lz + m.Size.Z / 2f + 512, turns: turns);
        Assert.NotNull(lot);
        Assert.True(lot.Fits);
        var spot = lot.Spot;
        // The street side turns with the tile (0 north, 1 west, 2 south, 3 east, counter-clockwise).
        int street = (tileRotation + lotRotations) & 3;
        Assert.Equal((street + turns) & 3, poi.FrontDirection(spot.Rotation));
        var (sx, sz) = poi.Footprint(spot.Rotation);
        switch (street)
        {
            case 0: Assert.Equal((lz + m.Size.Z, lx + (m.Size.X - sx) / 2), (spot.Z + sz, spot.X)); break;
            case 1: Assert.Equal((lx, lz + (m.Size.Z - sz) / 2), (spot.X, spot.Z)); break;
            case 2: Assert.Equal((lz, lx + (m.Size.X - sx) / 2), (spot.Z, spot.X)); break;
            case 3: Assert.Equal((lx + m.Size.X, lz + (m.Size.Z - sz) / 2), (spot.X + sx, spot.Z)); break;
        }
    }

    [Fact]
    public void A_trader_smaller_than_its_lot_stands_against_the_street_on_a_tile_turned_twice()
    {
        // rwg_tile_commercial_t_03: a 100 x 100 lot whose street is to the east before the tile turns. Turned twice
        // (rotation 2), the lot is at x 27..127, z 25..125 of the tile and its street is to the west (#384).
        var tile = new PrefabInfo("rwg_tile_commercial_t_03", "RWGTiles", new Int3(150, 25, 150), -4, 0, 0, ["streettile"], null)
        {
            Markers = [new PrefabMarker(new Int3(23, 4, 25), new Int3(100, 0, 100), MarkerType.POISpawn, "1", Rotations: 3)],
        };
        var trader = new PrefabInfo("trader_hugh", "POIs", new Int3(60, 21, 60), -1, 2, 0, ["trader"], null) { TraderArea = true };
        var lot = tile.RotatedMarkers(2).Single();
        Assert.Equal((new Int3(27, 4, 25), new Int3(100, 0, 100)), (lot.Start, lot.Size));

        var spot = PrefabPlacer.LotSpot(new PrefabSpot(-822, 49, -1872, 2), lot, trader);

        // Facing west, against the lot's west side and centred north to south: not 40 m back at x -755.
        Assert.Equal(1, trader.FrontDirection(spot.Rotation));
        Assert.Equal(new PrefabSpot(-822 + 27, 49 + 4 - 1, -1872 + 25 + 20, 3), spot);
    }

    [Fact]
    public void A_dragged_poi_keeps_its_lot_turn_if_it_fits_and_faces_the_street_if_not()
    {
        var world = TestWorlds.Flat(1024);
        var tile = Tile();
        var poi = Poi("shop", 36, 28);   // the lot is 40 x 30: fits facing the street or turned twice, not turned once
        var library = PrefabLibrary.Of([tile, poi]);
        world.Prefabs.Add(new PrefabInstance { Name = tile.Name, Position = new Int3(-150, 28, -150) });
        const float x = -120 + 512, z = -115 + 512;

        // Turned twice it fits, so it keeps the turn (#42).
        var kept = PrefabPlacer.SpotAt(world, library, poi, x, z, 0, out var lot, lotTurns: 2, faceStreetIfTurnedDoesNotFit: true);
        Assert.True(lot!.Fits);
        Assert.Equal(PrefabPlacer.SpotAt(world, library, poi, x, z, 0, out _, lotTurns: 2), kept);

        // Turned once it doesn't fit: without the option it stays out of the lot; with it, it faces the street in the lot.
        PrefabPlacer.SpotAt(world, library, poi, x, z, 0, out lot, lotTurns: 1);
        Assert.False(lot!.Fits);
        var facing = PrefabPlacer.SpotAt(world, library, poi, x, z, 0, out lot, lotTurns: 1, faceStreetIfTurnedDoesNotFit: true);
        Assert.True(lot!.Fits);
        Assert.Equal(PrefabPlacer.SpotAt(world, library, poi, x, z, 0, out _, lotTurns: 0), facing);
    }

    [Fact]
    public void A_poi_placed_without_lot_snapping_goes_where_it_is_put()
    {
        var world = TestWorlds.Flat(1024);
        var tile = Tile(lotRotations: 0);
        var poi = Poi("house", 20, 16, yOffset: -3, faceNorth: 2);
        var library = PrefabLibrary.Of([tile, poi]);
        world.Prefabs.Add(new PrefabInstance { Name = tile.Name, Position = new Int3(-150, 28, -150), Rotation = 0 });
        const float x = -120 + 512, z = -115 + 512;

        // Alt held (#60): no lot, centred on the cursor with the rotation asked for, also when dragged with a lot turn.
        var free = PrefabPlacer.SpotAt(world, library, poi, x, z, 1, out var lot, snapLots: false);
        Assert.Null(lot);
        Assert.Equal((-120 - 8, -115 - 10, 1), (free.X, free.Z, free.Rotation));
        var dragged = PrefabPlacer.SpotAt(world, library, poi, x, z, 1, out lot, lotTurns: 1, faceStreetIfTurnedDoesNotFit: true,
            snapLots: false);
        Assert.Null(lot);
        Assert.Equal(free, dragged);
    }

    [Fact]
    public void Too_big_poi_does_not_snap_into_a_lot()
    {
        var world = TestWorlds.Flat(1024);
        var tile = Tile();
        var poi = Poi("factory", 60, 60);
        var library = PrefabLibrary.Of([tile, poi]);
        world.Prefabs.Add(new PrefabInstance { Name = tile.Name, Position = new Int3(-150, 28, -150) });

        PrefabPlacer.SpotAt(world, library, poi, -120 + 512, -115 + 512, 0, out var lot);
        Assert.NotNull(lot);
        Assert.False(lot.Fits);
    }

    [Fact]
    public void Street_tiles_snap_to_a_neighbours_grid_and_match_its_height()
    {
        var world = TestWorlds.Flat(1024);
        var tile = Tile();
        var library = PrefabLibrary.Of([tile]);
        world.Prefabs.Add(new PrefabInstance { Name = tile.Name, Position = new Int3(150 - 512, 55 + 1 - 12, 0 - 512) });

        // Cursor in the next tile east: x 300..450, z 0..150 in grid coords.
        var spot = PrefabPlacer.SpotAt(world, library, tile, 320, 70, 0, out _);
        Assert.Equal(new PrefabSpot(300 - 512, 55 + 1 - 12, -512, 0), spot);

        // With no tile nearby it goes where it's put, centred on the cursor, and sits on the ground.
        var alone = PrefabPlacer.SpotAt(world, library, tile, 820, 820, 0, out _);
        Assert.Equal(new PrefabSpot(745 - 512, 40 + 1 - 12, 745 - 512, 0), alone);

        // Alt (no snapping) frees it beside a tile too.
        var free = PrefabPlacer.SpotAt(world, library, tile, 320, 70, 0, out _, snapTiles: false);
        Assert.Equal(new PrefabSpot(245 - 512, 40 + 1 - 12, -5 - 512, 0), free);
    }

    [Fact]
    public void Moving_a_street_tile_carries_and_turns_what_is_on_it()
    {
        var world = TestWorlds.Flat(1024);
        var tile = Tile();
        var poi = Poi("house", 20, 10);
        var library = PrefabLibrary.Of([tile, poi]);
        var t = new PrefabInstance { Name = tile.Name, Position = new Int3(0, 28, 0) };
        // A 20 x 10 house in the south-west corner of the tile, 5 m in from each edge.
        var h = new PrefabInstance { Name = "house", Position = new Int3(5, 37, 5) };
        world.Prefabs.AddRange([t, h]);

        PrefabPlacer.Move(world, library, t, new PrefabSpot(150, 30, 0, 1), flatten: false, new EditSession("Move"));

        // A counter-clockwise quarter turn takes the south-west corner to the south-east: x' = 150 - (5 + 10), z' = 5.
        Assert.Equal(new Int3(150 + 135, 39, 5), h.Position);
        Assert.Equal(1, h.Rotation);
        Assert.Equal(new Int3(150, 30, 0), t.Position);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Stale_tile_after_rollback_cannot_be_deleted_or_replaced(bool replace)
    {
        var world = TestWorlds.Flat(1024);
        var tile = Tile();
        var house = Poi("house", 20, 10);
        var library = PrefabLibrary.Of([tile, house]);
        var stale = new PrefabInstance { Name = tile.Name, Position = new Int3(0, 28, 0) };
        world.Prefabs.AddRange([stale, new PrefabInstance { Name = house.Name, Position = new Int3(5, 37, 5) }]);
        var height = world.Height.Data.ToArray();
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        Assert.False(edits.Run(world, "Failed edit", session =>
        {
            PrefabPlacer.Delete(world, library, stale, session);
            throw new InvalidOperationException();
        }));
        var restored = world.Prefabs.ToArray();
        Assert.NotSame(stale, restored[0]);
        var rejected = new EditSession("Edit stale tile", world);

        if (replace)
            Assert.Throws<ArgumentException>("old", () => PrefabPlacer.Replace(world, library, stale, house, flatten: true, rejected));
        else
            Assert.Throws<ArgumentException>("prefab", () => PrefabPlacer.Delete(world, library, stale, rejected));
        Assert.True(rejected.Bounds.IsEmpty);
        Assert.Equal(restored, world.Prefabs);
        Assert.Equal(height, world.Height.Data);
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void Deleting_a_street_tile_removes_what_is_on_it()
    {
        var world = TestWorlds.Flat(1024);
        var tile = Tile();
        var poi = Poi("house", 20, 10);
        var library = PrefabLibrary.Of([tile, poi]);
        var t = new PrefabInstance { Name = tile.Name, Position = new Int3(0, 28, 0) };
        world.Prefabs.AddRange([t, new PrefabInstance { Name = "house", Position = new Int3(5, 37, 5) },
            new PrefabInstance { Name = "house", Position = new Int3(200, 37, 5) }]);

        Assert.Equal(2, PrefabPlacer.Delete(world, library, t, new EditSession("Delete")));
        Assert.Single(world.Prefabs);
    }

    [Fact]
    public void Check_warns_about_overlap_water_and_slope()
    {
        var world = TestWorlds.Flat(1024);
        world.Water = new Grid<byte>(world.Size, world.Size);
        var info = Poi("cabin", 20, 20);
        var library = PrefabLibrary.Of([info]);
        world.Prefabs.Add(new PrefabInstance { Name = "cabin", Position = new Int3(0, 39, 0) });

        Assert.Contains("overlaps cabin", PrefabPlacer.Check(world, library, info, new PrefabSpot(10, 39, 10, 0)));
        Assert.Empty(PrefabPlacer.Check(world, library, info, new PrefabSpot(30, 39, 0, 0)));

        world.Water[512 + 100, 512 + 100] = 45;
        Assert.Contains(PrefabPlacer.Check(world, library, info, new PrefabSpot(95, 39, 95, 0)), p => p.EndsWith("under water"));

        world.Height[512 - 100, 512 - 100] = World.MetresToHeight(60);
        Assert.Contains("ground varies by 20 m", PrefabPlacer.Check(world, library, info, new PrefabSpot(-105, 39, -105, 0)));
        Assert.Contains("outside the world", PrefabPlacer.Check(world, library, info, new PrefabSpot(510, 39, 0, 0)));
    }

    [Fact]
    public void Street_tile_parts_land_on_their_markers()
    {
        var tile = Tile();
        var part = new PrefabInfo("part_light", "Parts", new Int3(1, 4, 1), 0, 0, 0, ["part"], null);
        var library = PrefabLibrary.Of([tile, part]);
        var parts = PrefabPlacer.MarkerParts(library, tile, new PrefabSpot(-150, 28, -150, 0), seed: 1);
        var light = Assert.Single(parts);
        Assert.Equal(new Int3(-150 + 70, 28 + 12, -150 + 70), light.Position);
    }

    [Fact]
    public void Parts_are_picked_as_RWG_picks_them()
    {
        // Two parts in one group, far enough apart not to overlap, both with chance 0: RWG takes the first in the
        // order it walks them (#21). Wilderness POIs keep file order, so it is always part_a; towns shuffle first.
        static PrefabInfo Poi(float chance) => new("poi", "POIs", new Int3(40, 10, 40), 0, 0, 0, ["rural"], null)
        {
            Markers =
            [
                new PrefabMarker(new Int3(5, 1, 5), new Int3(1, 1, 1), MarkerType.PartSpawn, "car", PartChance: chance, Part: "part_a"),
                new PrefabMarker(new Int3(30, 1, 30), new Int3(1, 1, 1), MarkerType.PartSpawn, "car", PartChance: chance, Part: "part_b"),
            ],
        };
        PrefabInfo Part(string name) => new(name, "Parts", new Int3(1, 2, 1), 0, 0, 0, ["part"], null);
        var library = PrefabLibrary.Of([Poi(0), Part("part_a"), Part("part_b")]);
        var spot = new PrefabSpot(0, 20, 0, 0);

        var unshuffled = Enumerable.Range(1, 40).Select(seed => PrefabPlacer.MarkerParts(library, Poi(0), spot, seed, shuffle: false).Single().Name);
        Assert.All(unshuffled, name => Assert.Equal("part_a", name));
        var shuffled = Enumerable.Range(1, 40).Select(seed => PrefabPlacer.MarkerParts(library, Poi(0), spot, seed).Single().Name).ToHashSet();
        Assert.Equal(["part_a", "part_b"], shuffled.Order());

        // Equal chances in file order: the first is taken on a roll of 0.5 or under, else the second (its sum is 1).
        var picks = Enumerable.Range(1, 400).Select(seed => PrefabPlacer.MarkerParts(library, Poi(1), spot, seed, shuffle: false).Single().Name).ToList();
        Assert.InRange(picks.Count(n => n == "part_a"), 160, 240);
    }

    [Fact]
    public void Spawn_points_stand_a_metre_above_the_ground_and_undo()
    {
        var world = TestWorlds.Flat(1024, 40.4f);
        var undo = new UndoStack();
        var session = new EditSession("Add spawn");
        var spawn = SpawnHelper.Add(world, 600, 700, 90, session);
        undo.Push(session);
        Assert.Equal(new[] { 88f, 42f, 188f }, new[] { spawn.X, spawn.Y, spawn.Z });
        Assert.Same(spawn, SpawnHelper.Near(world, 603, 698, 8));
        Assert.Null(SpawnHelper.Near(world, 650, 700, 8));

        undo.Undo();
        Assert.Empty(world.Spawns);
    }

    [Fact]
    public void Near_finds_the_shown_spawn_while_a_background_edit_runs()
    {
        var world = TestWorlds.Flat(1024, 40.4f);
        var spawn = SpawnHelper.Add(world, 600, 700, 90, new EditSession("Add spawn"));
        world.HoldShownPrefabs();
        world.Spawns.Remove(spawn); // as a background stage takes it down

        Assert.Same(spawn, SpawnHelper.Near(world, 603, 698, 8));

        world.ShowLivePrefabs();
        Assert.Null(SpawnHelper.Near(world, 603, 698, 8));
    }

    [Fact]
    public void Replacing_keeps_the_centre_facing_and_ground()
    {
        var world = TestWorlds.Flat(1024);
        var cabin = Poi("cabin", 20, 10, yOffset: -2, faceNorth: 0);
        var barn = Poi("barn", 30, 16, yOffset: -4, faceNorth: 1);
        var library = PrefabLibrary.Of([cabin, barn]);
        // A cabin facing west (rotation 1, so 10 x 20) with its centre at world (5, 10), on ground 40.
        var old = new PrefabInstance { Name = "cabin", Position = new Int3(0, 39, 0), Rotation = 1 };
        world.Prefabs.AddRange([new PrefabInstance { Name = "barn", Position = new Int3(300, 37, 300) }, old]);

        var (placed, lot) = PrefabPlacer.Replace(world, library, old, barn, flatten: false, new EditSession("Replace"));

        Assert.Null(lot);
        Assert.DoesNotContain(old, world.Prefabs);
        Assert.Same(placed, world.Prefabs[1]); // same line in prefabs.xml
        Assert.Equal(2, placed.Rotation);      // still facing west: barn faces north at 1
        Assert.Equal(barn.FrontDirection(placed.Rotation), cabin.FrontDirection(old.Rotation));
        // 30 x 16 centred on (5, 10), on the same ground: 40 + 1 - 4.
        Assert.Equal(new Int3(-10, 37, 2), placed.Position);
    }

    [Fact]
    public void A_missing_prefab_can_be_picked_across_its_drawn_square()
    {
        var world = TestWorlds.Flat(128);
        var missing = new PrefabInstance { Name = "missing", Position = new Int3(-5, 40, 3), Rotation = 1 };
        world.Prefabs.Add(missing);

        for (int z = 2; z <= 11; z++)
            for (int x = -6; x <= 3; x++)
                Assert.Same(x >= -5 && x < 3 && z >= 3 && z < 11 ? missing : null,
                    WorldQuery.PrefabAt(world, x, z, PrefabLibrary.Empty));
    }

    [Theory]
    [InlineData(41, true, null)]
    [InlineData(36, true, -5)]
    [InlineData(39, false, null)]
    public void Replacing_a_missing_prefab_uses_saved_facts_and_undo_restores_it_and_its_parts(
        int y, bool groundLevel, int? appliedOffset)
    {
        var world = TestWorlds.Flat(128);
        var shop = Poi("shop", 12, 6, yOffset: -4, faceNorth: 2);
        var car = new PrefabInfo("part_car", "Parts", new Int3(3, 2, 5), 0, 0, 0, ["part"], null);
        var library = PrefabLibrary.Of([shop, car]);
        var stored = new StoredPrefabInfo("missing", new Int3(20, 10, 10), -2, 3, [], 0, false, false, false);
        var old = new PrefabInstance
        {
            Name = "missing", Position = new Int3(0, y, 0), Rotation = 1,
            GroundLevel = groundLevel, GroundLevelOffset = appliedOffset,
        };
        var part = new PrefabInstance { Name = car.Name, Position = new Int3(5, 41, 15) };
        var outside = new PrefabInstance { Name = car.Name, Position = new Int3(5, 41, 16) };
        world.Prefabs.AddRange([old, part, outside]);
        var undo = new UndoStack();
        var edits = new EditRunner(undo);

        Assert.True(edits.Run(world, "Replace", session =>
            PrefabPlacer.Replace(world, library, old, shop, flatten: false, session, stored)));

        Assert.Collection(world.Prefabs, placed =>
        {
            Assert.Equal(shop.Name, placed.Name);
            Assert.Equal(0, placed.Rotation);
            Assert.Equal(new Int3(-1, 37, 7), placed.Position);
        }, p => Assert.Same(outside, p));
        var step = undo.Undo();
        Assert.NotNull(step);
        Assert.Equal(new GridRect(63, 64, 75, 84), step.Bounds);
        Assert.Collection(world.Prefabs, restored =>
        {
            Assert.Equal((old.Name, old.Position, old.Rotation), (restored.Name, restored.Position, restored.Rotation));
            Assert.Equal((groundLevel, appliedOffset), (restored.GroundLevel, restored.GroundLevelOffset));
        }, p => Assert.Equal(part.Position, p.Position), p => Assert.Equal(outside.Position, p.Position));
    }

    [Fact]
    public void Deleting_a_missing_prefab_uses_its_saved_size_to_remove_its_parts()
    {
        var world = TestWorlds.Flat(128);
        var library = PrefabLibrary.Of([new PrefabInfo("part_car", "Parts", new Int3(3, 2, 5), 0, 0, 0, ["part"], null)]);
        var stored = new StoredPrefabInfo("missing", new Int3(20, 10, 10), -2, 3, [], 0, false, false, false);
        var old = new PrefabInstance { Name = "missing", Position = new Int3(0, 39, 0), Rotation = 1 };
        var outside = new PrefabInstance { Name = "part_car", Position = new Int3(5, 41, 16) };
        world.Prefabs.AddRange([old, new PrefabInstance { Name = "part_car", Position = new Int3(5, 41, 15) }, outside]);
        var undo = new UndoStack();

        Assert.True(new EditRunner(undo).Run(world, "Delete", session =>
            Assert.Equal(2, PrefabPlacer.Delete(world, library, old, session, stored))));

        Assert.Same(outside, Assert.Single(world.Prefabs));
        undo.Undo();
        Assert.Equal(["missing", "part_car", "part_car"], world.Prefabs.Select(p => p.Name));
    }

    [Fact]
    public void Replacing_a_missing_prefab_without_facts_keeps_the_one_metre_fallback()
    {
        var world = TestWorlds.Flat(128);
        var shop = Poi("shop", 12, 6, yOffset: -4, faceNorth: 1);
        var library = PrefabLibrary.Of([shop]);
        var old = new PrefabInstance { Name = "missing", Position = new Int3(0, 40, 0), Rotation = 1 };
        world.Prefabs.Add(old);

        Assert.True(new EditRunner(new UndoStack()).Run(world, "Replace", session =>
            PrefabPlacer.Replace(world, library, old, shop, flatten: false, session)));

        var placed = Assert.Single(world.Prefabs);
        Assert.Equal(2, placed.Rotation);
        Assert.Equal(new Int3(-6, 36, -2), placed.Position);
    }

    [Fact]
    public void Moving_a_poi_carries_its_parts_and_replacing_it_drops_them()
    {
        var world = TestWorlds.Flat(1024);
        var station = Poi("gas_station", 40, 40);
        var car = new PrefabInfo("part_car", "Parts", new Int3(3, 2, 5), 0, 0, 0, ["part"], null);
        var library = PrefabLibrary.Of([station, car, Poi("shop", 20, 20)]);
        var s = new PrefabInstance { Name = "gas_station", Position = new Int3(0, 40, 0) };
        var c = new PrefabInstance { Name = "part_car", Position = new Int3(10, 41, 10) };
        world.Prefabs.AddRange([s, c]);

        PrefabPlacer.Move(world, library, s, new PrefabSpot(100, 42, 0, 0), flatten: false, new EditSession("Move"));
        Assert.Equal(new Int3(110, 43, 10), c.Position);

        PrefabPlacer.Replace(world, library, s, library.Find("shop")!, flatten: false, new EditSession("Replace"));
        Assert.Equal(["shop"], world.Prefabs.Select(p => p.Name));
    }

    [Fact]
    public void Poi_snaps_to_the_edges_of_a_street_tile()
    {
        var world = TestWorlds.Flat(1024);
        var house = Poi("house", 20, 30);
        var tile = Tile();
        var library = PrefabLibrary.Of([house, tile]);
        world.Prefabs.Add(new PrefabInstance { Name = tile.Name, Position = new Int3(0, 40, 0) });

        // 3 m east of the tile and 2 m north of its south edge: against its east side, lined up with its south edge.
        var spot = PrefabPlacer.SnapToTiles(world, library, house, new PrefabSpot(153, 40, 2, 0), 4);
        Assert.Equal((150, 0), (spot.X, spot.Z));

        // Inside the tile, 3 m from its west side: flush with that side.
        spot = PrefabPlacer.SnapToTiles(world, library, house, new PrefabSpot(3, 40, 100, 0), 4);
        Assert.Equal((0, 100), (spot.X, spot.Z));

        // Out of reach: left where it is.
        Assert.Equal(new PrefabSpot(160, 40, 2, 0), PrefabPlacer.SnapToTiles(world, library, house, new PrefabSpot(160, 40, 2, 0), 4));
    }

    [Fact]
    public void A_poi_snapped_beside_a_road_takes_the_road_height()
    {
        var world = TestWorlds.Flat(1024, 43);
        var house = Poi("house", 20, 30);
        var tile = Tile();
        var library = PrefabLibrary.Of([house, tile]);
        world.Prefabs.Add(new PrefabInstance { Name = tile.Name, Position = new Int3(0, 40, 0) });
        // A road at 40 m under where the house lands once snapped, with the ground round it at 43 m.
        var cells = PrefabPlacer.Footprint(world, house, 150, 0, 0);
        world.Roads = new Grid<byte>(world.Size, world.Size);
        for (int z = cells.Z0; z < cells.Z1; z++)
            for (int x = cells.X0; x < cells.X0 + 4; x++)
            {
                world.Roads[x, z] = 1;
                world.Height[x, z] = World.MetresToHeight(40);
            }

        var spot = PrefabPlacer.SnapToTiles(world, library, house, new PrefabSpot(153, 40, 2, 0), 4);
        Assert.Equal((150, 0), (spot.X, spot.Z));
        Assert.Equal(PrefabPlacer.PrefabY(house, 40), spot.Y);
    }

    [Fact]
    public void Poi_does_not_snap_to_other_pois()
    {
        var world = TestWorlds.Flat(1024);
        var house = Poi("house", 20, 30);
        var library = PrefabLibrary.Of([house]);
        world.Prefabs.Add(new PrefabInstance { Name = "house", Position = new Int3(0, 40, 0) });
        var spot = new PrefabSpot(23, 40, 2, 0);
        Assert.Equal(spot, PrefabPlacer.SnapToTiles(world, library, house, spot, 4));
    }

    [Fact]
    public void A_poi_covering_another_ones_centre_replaces_it()
    {
        var world = TestWorlds.Flat(1024);
        var house = Poi("house", 20, 30);
        var library = PrefabLibrary.Of([house]);
        var old = new PrefabInstance { Name = "house", Position = new Int3(0, 40, 0) };
        world.Prefabs.Add(old);

        Assert.Equal([old], PrefabPlacer.Covered(world, library, house, new PrefabSpot(5, 40, 5, 0)));
        Assert.Empty(PrefabPlacer.Covered(world, library, house, new PrefabSpot(15, 40, 0, 0)));
    }

    [Fact]
    public void A_street_tile_replaces_a_tile_whose_centre_it_covers_and_cannot_partly_overlap_one()
    {
        var world = TestWorlds.Flat(1024);
        var tile = Tile();
        var house = Poi("house", 20, 30);
        var library = PrefabLibrary.Of([tile, house]);
        var old = new PrefabInstance { Name = tile.Name, Position = new Int3(0, 29, 0) };
        world.Prefabs.Add(old);

        // Over its middle: replaced, nothing in the way.
        var over = new PrefabSpot(40, 29, -30, 0);
        var covered = PrefabPlacer.Covered(world, library, tile, over);
        Assert.Equal([old], covered);
        Assert.Null(PrefabPlacer.TileInTheWay(world, library, tile, over, covered));

        // Partly over it: in the way, and not replaced.
        var partly = new PrefabSpot(100, 29, 0, 0);
        Assert.Empty(PrefabPlacer.Covered(world, library, tile, partly));
        Assert.Equal(old, PrefabPlacer.TileInTheWay(world, library, tile, partly));

        // Clear of it, and POIs never count.
        Assert.Null(PrefabPlacer.TileInTheWay(world, library, tile, new PrefabSpot(150, 29, 0, 0)));
        Assert.Null(PrefabPlacer.TileInTheWay(world, library, house, new PrefabSpot(10, 40, 10, 0)));
    }
}
