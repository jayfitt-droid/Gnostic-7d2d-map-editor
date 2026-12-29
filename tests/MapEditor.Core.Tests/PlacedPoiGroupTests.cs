using System.IO.Compression;
using System.Numerics;
using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class PlacedPoiGroupTests
{
    private static readonly PrefabInfo Shop = new("shop", "", new(40, 10, 60), 0, 0, 0, [], null);
    private static readonly PrefabInfo Part = Shop with { Name = "part", Size = new(2, 2, 2), Tags = ["part"] };
    private static readonly PrefabInfo Tile = Shop with { Name = "rwg_tile_downtown_straight", Size = new(150, 15, 150) };
    private static readonly PrefabLibrary Library = PrefabLibrary.Of([Shop, Part,
        .. TownGenerator.ShapeNames.Select(shape => Tile with { Name = "rwg_tile_downtown_" + shape })]);
    private static readonly RwgMixer Mixer = RwgMixer.Parse(XDocument.Parse("""
        <rwgmixer><world><property name="world_size" value="0,99999"/></world>
          <township name="town"/>
          <district name="downtown"><property name="spawn_weight" value="1"/><property name="required_township" value="town"/></district>
        </rwgmixer>
        """), 1024);

    private static PoiGroup Definition() => new(new PoiGroupFile("rwg_group_test.xml", "Test",
        [new(Shop.Name, new(0, 41, 0), 0), new(Shop.Name, new(60, 47, 0), 0)]), Library);

    private static PoiGroupPlacement Place(World world, EditRunner edits, int x, int z)
    {
        PoiGroupPlacement placed = null!;
        Assert.True(edits.Run(world, "Place", s => placed = new PoiGroupPlacer(world, Library).Place(Definition(), x, z, 0, s)));
        return placed;
    }

    private static PrefabGroup Select(World world) =>
        new(world, Library, [world.Prefabs.First(p => p.Group is not null)], []);

    [Fact]
    public void Raising_and_lowering_ten_times_and_moving_away_and_back_preserve_the_band()
    {
        var world = TestWorlds.Flat(512);
        for (int z = 0; z < world.Size; z++)
            for (int x = 0; x < world.Size; x++) world.Height[x, z] = (ushort)(40 * 257 + x * 21);
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        var placed = Place(world, edits, 130, 256);
        var group = Assert.IsType<PlacedPoiGroup>(placed.Placed[0].Group);
        Assert.All(placed.Placed, p => Assert.Same(group, p.Group));
        Assert.Null(placed.Placed[0].CloneAsNew().Group);
        Assert.Same(group, placed.Placed[0].Clone().Group);
        Assert.True(PlacedGroupSites.Read(world, PrefabLibrary.Empty).Contains(130, 256)); // The closed gap.
        var part = new PrefabInstance { Name = Part.Name, Position = placed.Placed[0].Position };
        Assert.True(edits.Run(world, "Add rider", s =>
        {
            s.TouchList(world.Prefabs, p => p.Clone(), GridRect.Empty);
            world.Prefabs.Add(part);
        }));
        var startingHeights = world.Height.Data.ToArray();
        var startingPositions = world.Prefabs.Select(p => p.Position).ToArray();
        for (int i = 0; i < 20; i++)
            Assert.True(edits.Run(world, "Nudge", s => Select(world).NudgeHeight(i < 10 ? 1 : -1, s)));
        Assert.Equal(startingHeights, world.Height.Data);
        Assert.Equal(startingPositions, world.Prefabs.Select(p => p.Position));
        Assert.NotNull(undo.Undo());
        Assert.Equal(group.Ground + 1, world.Prefabs[0].Group!.Ground);
        Assert.NotNull(undo.Redo());

        Assert.True(edits.Run(world, "Move", s => Assert.Null(Select(world).Apply(195, 0, 0, false, true, s))));
        Assert.Equal(40 * 257 + 130 * 21, world.Height[130, 256]);
        Assert.Equal(6, world.Prefabs[1].Position.Y - world.Prefabs[0].Position.Y);
        Assert.Equal(world.Prefabs[0].Position, world.Prefabs[2].Position);
        Assert.True(edits.Run(world, "Move back", s => Assert.Null(Select(world).Apply(-195, 0, 0, false, true, s))));
        Assert.Equal(startingHeights, world.Height.Data);
        Assert.Equal(startingPositions, world.Prefabs.Select(p => p.Position));

        Assert.True(edits.Run(world, "Turn", s => Assert.Null(Select(world).Apply(0, 0, 1, false, true, s))));
        Assert.All(world.Prefabs, p => Assert.Equal(1, p.Rotation));
        Assert.NotNull(undo.Undo());
        Assert.Equal(startingPositions, world.Prefabs.Select(p => p.Position));
        Assert.Equal(startingHeights, world.Height.Data);
        Assert.True(edits.Run(world, "Blocked", s => Assert.Contains("outside", Select(world).Apply(-300, 0, 0, false, true, s))));
        Assert.Equal(startingHeights, world.Height.Data);

        Assert.True(edits.Run(world, "Ungroup", s => Select(world).Ungroup(s)));
        Assert.All(world.Prefabs, p => Assert.Null(p.Group));
        Assert.Equal(startingHeights, world.Height.Data);
        Assert.NotNull(undo.Undo());
        Assert.True(edits.Run(world, "Delete", s => Assert.Null(Select(world).Delete(s))));
        Assert.Empty(world.Prefabs);
        Assert.NotNull(undo.Undo());
        Assert.Equal(startingHeights, world.Height.Data);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(-1, false)]
    [InlineData(1, true)]
    [InlineData(-1, true)]
    public void Height_nudge_reports_the_group_name_and_the_heights_of_its_members(int blocks, bool sameHeight)
    {
        var world = TestWorlds.Flat(512);
        var edits = new EditRunner(new UndoStack());
        var definition = new PoiGroup(new PoiGroupFile("rwg_group_test.xml", "Test",
            [new(Shop.Name, new(0, 41, 0), 0), new(Shop.Name, new(60, sameHeight ? 41 : 47, 0), 0)]), Library);
        PoiGroupPlacement placed = null!;
        Assert.True(edits.Run(world, "Place", s => placed = new PoiGroupPlacer(world, Library).Place(definition, 130, 256, 0, s)));
        var first = placed.Placed[0].Position;
        // The rider is higher than every member, so it would show in the range.
        var rider = new PrefabInstance { Name = Part.Name, Position = first with { Y = first.Y + 9 } };
        world.Prefabs.Add(rider);
        string? status = null;

        Assert.True(edits.Run(world, "Nudge", s => status = Select(world).NudgeHeight(blocks, s)));

        int low = first.Y + blocks;
        Assert.Equal(first.Y + 9 + blocks, rider.Position.Y);
        Assert.Equal(sameHeight ? $"Test is now at y {low}." : $"Test is now at y {low} to {low + 6}.", status);
    }

    [Fact]
    public void Clipboard_keeps_a_group_rigid_in_a_mixed_selection_and_assigns_a_new_identity()
    {
        var world = TestWorlds.Flat(1024);
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        var placed = Place(world, edits, 200, 200);
        PrefabInstance loose = null!;
        Assert.True(edits.Run(world, "Loose", s => loose = PrefabPlacer.Place(world, Shop,
            new(-230, 49, -320, 0), false, s, false, Library)));
        var copy = PrefabClipboard.Capture(world, Library, [placed.Placed[0], loose], [], _ => false, out _);
        Assert.Equal(3, copy.Count);
        var pending = PrefabClipboard.Parse(copy.Serialize())!.PreparePaste(world, Library, _ => false, out _);
        var (dx, dz) = pending.DeltaTo(185, 185);
        GroupPasteResult pasted = null!;
        Assert.True(edits.Run(world, "Paste", s => pasted = pending.Paste(dx, dz, 1, false, s)));
        Assert.Null(pasted.Problem);
        var members = pasted.Prefabs.Where(p => p.Group is not null).ToArray();
        Assert.Equal(2, members.Length);
        Assert.Null(Assert.Single(pasted.Prefabs, p => p.Group is null).Group);
        Assert.NotEqual(placed.Placed[0].Group!.Id, members[0].Group!.Id);
        Assert.Same(members[0].Group, members[1].Group);
        Assert.Equal(6, members[1].Position.Y - members[0].Position.Y);
        Assert.NotNull(undo.Undo());
        Assert.Equal(3, world.Prefabs.Count);
    }

    [Fact]
    public void Original_version_one_clipboard_text_still_pastes_loose_prefabs()
    {
        string text = "Gnostic map selection\n" + """
            {"Version":1,"Prefabs":[{"Name":"shop","Type":"model","X":0,"Z":0,"Rotation":0,"Y":41,
              "AtGroundLevel":false,"SourceGround":40,"Parent":null,"Attributes":[]}],"Spawns":[]}
            """;
        var world = TestWorlds.Flat(256);
        var copy = PrefabClipboard.Parse(text);
        Assert.NotNull(copy);
        var pending = copy.PreparePaste(world, Library, _ => false, out int skipped);
        Assert.Equal(0, skipped);
        Assert.True(new EditRunner(new UndoStack()).Run(world, "Paste", s => Assert.Null(pending.Paste(0, 0, 0, false, s).Problem)));
        Assert.Null(Assert.Single(world.Prefabs).Group);
    }

    [Theory]
    [InlineData(GeneratorStage.Highways)]
    [InlineData(GeneratorStage.Wilderness)]
    public void Removing_old_road_or_wilderness_records_preserves_even_the_gap(GeneratorStage stage)
    {
        var world = TestWorlds.Flat(512, roads: true);
        var settings = new GeneratorSettings();
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        var path = new RoadPath([new(50, 256), new(460, 256)], RoadType.Gravel, 5);
        Assert.True(edits.Run(world, "Old road", s =>
        {
            var ground = GroundRecord.Capture(world, path, () => RoadOp.Draw(world, path, s, (_, line) =>
                Enumerable.Repeat(48f, line.Count).ToArray()));
            var road = new HighwayRoad { Ground = ground, Type = RoadType.Gravel };
            if (stage == GeneratorStage.Highways) settings.PlacedRoads.Add(road);
            else settings.PlacedWilderness.Add(new WildernessPoi { Drawn = true, Road = road });
        }));
        var placed = Place(world, edits, 256, 256);
        var record = PlacedPrefab.Of(placed.Placed[0]); // A value match must never choose this member.
        if (stage == GeneratorStage.Highways) settings.PlacedRoads[0].Prefabs.Add(record);
        else settings.PlacedWilderness[0].Prefabs.Add(record);
        var before = world.Height.Data.ToArray();
        var stages = new GeneratorStages(world, settings, new(StampLibrary.Empty, Mixer, Library, BiomeTable.Vanilla));
        Assert.True(edits.Run(world, "Remove", s => stages.Remove(stage, s)));
        AssertSite(world, placed);
        Assert.Equal((byte)RoadType.None, world.Roads![90, 256]);
        Assert.NotNull(undo.Undo());
        Assert.Equal(before, world.Height.Data);
        AssertSite(world, placed);
    }

    [Fact]
    public void Legacy_ground_records_leave_the_group_alone()
    {
        var world = TestWorlds.Flat(512, roads: true);
        var edits = new EditRunner(new UndoStack());
        var placed = Place(world, edits, 256, 256);
        using var bytes = new MemoryStream();
        using (var writer = new BinaryWriter(new DeflateStream(bytes, CompressionMode.Compress, true)))
        {
            foreach (byte kind in new byte[] { 1, 3, 2 })
            {
                writer.Write(kind);
                writer.Write(256);
                writer.Write(200);
                writer.Write(120);
                for (int x = 0; x < 120; x++)
                    if (kind == 1) writer.Write((short)257);
                    else if (kind == 3) writer.Write(257);
                    else writer.Write((byte)RoadType.Gravel);
            }
            writer.Write((byte)0);
        }
        Assert.True(edits.Run(world, "Remove legacy road", s => GroundRecord.Restore(world, bytes.ToArray(), s)));
        AssertSite(world, placed);
        Assert.Equal(42 * 257, world.Height[200, 256]);
        Assert.Equal((byte)RoadType.Gravel, world.Roads![200, 256]);
        Assert.Equal((byte)RoadType.None, world.Roads[256, 256]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Terrain_preserves_members_and_riders_relevels_land_and_undoes_as_one_edit(bool area)
    {
        var world = TestWorlds.Flat(1024, 115, water: true, roads: true);
        world.Biomes = new IndexedLayer(new Grid<byte>(128, 128), [BiomeLayout.ForestColor]);
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        var placed = Place(world, edits, 384, 384);
        var part = new PrefabInstance { Name = Part.Name, Position = placed.Placed[0].Position };
        world.Prefabs.Add(part);
        var settings = new GeneratorSettings { Terrain = { BaseHeight = 40, Edges = [EdgeStyle.None, EdgeStyle.None, EdgeStyle.None, EdgeStyle.None] } };
        var generator = new GeneratorStages(world, settings, new(StampLibrary.Empty, Mixer, Library, BiomeTable.Vanilla));
        GridRect? region = area ? new(1, 1, 2, 2) : null;
        var before = world.Height.Data.ToArray();
        Assert.False(edits.Run(world, "Cancelled", s =>
        {
            generator.Terrain(s, area: region);
            throw new OperationCanceledException();
        }));
        Assert.Equal(before, world.Height.Data);
        AssertSite(world, placed);
        Assert.True(edits.Run(world, "Terrain", s => generator.Terrain(s, area: region)));
        AssertSite(world, placed);
        Assert.Contains(world.Prefabs, p => p.Name == part.Name && p.Position == part.Position && p.Group is null);
        Assert.NotSame(placed.Placed[0].Group, world.Prefabs[0].Group);
        Assert.NotNull(undo.Undo());
        Assert.Equal(before, world.Height.Data);
        AssertSite(world, placed);
    }

    [Fact]
    public void Town_and_stage_run_and_remove_keep_the_site_and_members()
    {
        var world = TestWorlds.Flat(1200, roads: true);
        world.Biomes = new IndexedLayer(new Grid<byte>(150, 150), [BiomeLayout.ForestColor]);
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        var selection = new GridRect(300, 300, 900, 900);
        var placed = Place(world, edits, 525, 525);
        var sites = PlacedGroupSites.Read(world, Library);
        Assert.True(sites.Contains(525, 525));
        var options = new TownOptions(Mixer.Townships.Single(t => t.Name == "town"), 123) { ReplacePrefabs = true };
        var plan = TownGenerator.Plan(world, Library, Mixer, BiomeTable.Vanilla, selection, options);
        Assert.NotEmpty(plan.Tiles);
        Assert.All(plan.Tiles, tile => Assert.False(sites.Overlaps(new GridRect(selection.X0 + tile.Cx * 150, selection.Z0 + tile.Cz * 150,
            selection.X0 + (tile.Cx + 1) * 150, selection.Z0 + (tile.Cz + 1) * 150))));
        Assert.DoesNotContain(plan.Removed, p => p.Group is not null);
        Assert.True(edits.Run(world, "Town tool", s => TownGenerator.Apply(world, Library, plan, s)));
        AssertSite(world, placed);
        var settings = new GeneratorSettings();
        var generator = new GeneratorStages(world, settings, new(StampLibrary.Empty, Mixer, Library, BiomeTable.Vanilla));
        Assert.True(edits.Run(world, "Town sites", s => generator.Towns(s)));
        AssertSite(world, placed);
        Assert.True(edits.Run(world, "Features", s => generator.Features(s)));
        AssertSite(world, placed);
        Assert.True(edits.Run(world, "Highways", s => generator.Highways(s)));
        AssertSite(world, placed);
        Assert.True(edits.Run(world, "Wilderness", s => generator.Wilderness(s)));
        AssertSite(world, placed);
        Assert.True(edits.Run(world, "Spawn points", s => generator.Spawns(s)));
        AssertSite(world, placed);
        foreach (var stage in new[] { GeneratorStage.Spawns, GeneratorStage.Wilderness, GeneratorStage.Highways, GeneratorStage.Features })
        {
            Assert.True(edits.Run(world, "Remove", s => generator.Remove(stage, s)));
            AssertSite(world, placed);
        }
        Assert.True(edits.Run(world, "Draw road through gap", s => RoadOp.Draw(world,
            new RoadPath([new Vector2(450, 525), new Vector2(600, 525)], RoadType.Gravel, 3), s)));
        Assert.Equal((byte)RoadType.None, world.Roads![525, 525]);
        AssertSite(world, placed);
    }

    [Fact]
    public void Replacing_one_piece_is_blocked_and_a_new_group_replaces_the_whole_old_group()
    {
        var world = TestWorlds.Flat(512);
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        var old = Place(world, edits, 256, 256);
        var rider = new PrefabInstance { Name = Part.Name, Position = old.Placed[1].Position };
        world.Prefabs.Add(rider);
        var piece = old.Placed[0];
        var spot = new PrefabSpot(piece.Position.X, 41, piece.Position.Z, 0);
        var covered = PrefabPlacer.Covered(world, Library, Shop, spot);
        Assert.Single(covered);
        Assert.False(edits.Run(world, "Replace one piece", s => PrefabPlacer.Delete(world, Library, covered[0], s)));
        var placer = new PoiGroupPlacer(world, Library);
        var plan = placer.Plan(Definition(), 194, 256, 0);
        Assert.Null(plan.Blocked);
        Assert.Equal(3, plan.Replaced.Count);
        var placed = Place(world, edits, 194, 256);
        Assert.Equal(2, world.Prefabs.Count);
        Assert.Equal(3, placed.Replaced);
        Assert.NotNull(undo.Undo());
        Assert.Equal(3, world.Prefabs.Count);
    }

    [Fact]
    public void Missing_members_can_be_selected_and_deleted_but_cannot_move()
    {
        var world = TestWorlds.Flat(512);
        var edits = new EditRunner(new UndoStack());
        var placed = Place(world, edits, 256, 256);
        var hit = WorldQuery.PrefabAt(world, placed.Placed[0].Position.X + 30, placed.Placed[0].Position.Z + 50,
            PrefabLibrary.Empty);
        Assert.Same(placed.Placed[0], hit);
        var group = new PrefabGroup(world, PrefabLibrary.Empty, [hit!], []);
        Assert.True(edits.Run(world, "Move", s => Assert.Contains("missing", group.Apply(10, 0, 0, false, true, s))));
        AssertSite(world, placed);
        Assert.True(edits.Run(world, "Delete", s => Assert.Null(group.Delete(s))));
        Assert.Empty(world.Prefabs);
    }

    [Fact]
    public void Importing_heights_neutralises_the_old_group_ground_record()
    {
        var world = TestWorlds.Flat(512, 40.1f);
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        var placed = Place(world, edits, 256, 256);
        Assert.NotEmpty(placed.Placed[0].Group!.GroundRecord);
        var imported = TestWorlds.Flat(512, 40).Height;
        Assert.True(edits.Run(world, "Import", s => HeightmapFile.ApplyImported(world, imported, null, Library, s)));
        Assert.Empty(world.Prefabs[0].Group!.GroundRecord);
        Assert.True(edits.Run(world, "Delete", s => Assert.Null(Select(world).Delete(s))));
        Assert.Equal(imported.Data, world.Height.Data);
        Assert.NotNull(undo.Undo());
        AssertSite(world, placed);
    }

    [Fact]
    public async Task Cancelling_background_terrain_restores_group_members_ground_and_record()
    {
        var world = TestWorlds.Flat(512, 95);
        world.Biomes = new IndexedLayer(new Grid<byte>(64, 64), [BiomeLayout.ForestColor]);
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        var placed = Place(world, edits, 256, 256);
        var oldRecord = placed.Placed[0].Group;
        var oldHeights = world.Height.Data.ToArray();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var settings = new GeneratorSettings();
        var generator = new GeneratorStages(world, settings, new(StampLibrary.Empty, Mixer, Library, BiomeTable.Vanilla));

        Assert.False(await edits.RunInBackgroundAsync(world, "Terrain", session =>
        {
            generator.Terrain(session, cancel: cancel.Token);
            Assert.Same(oldRecord, world.ShownPrefabs[0].Group);
            cancel.Cancel();
        }, cancel: cancel.Token));

        Assert.Equal(oldHeights, world.Height.Data);
        Assert.Same(oldRecord, world.Prefabs[0].Group);
        AssertSite(world, placed);
        Assert.NotNull(undo.Undo()); // The only recorded edit is the placement.
        Assert.Empty(world.Prefabs);
    }

    [Fact]
    public void Taking_down_a_built_town_leaves_placed_group_members_in_the_old_cells()
    {
        var world = TestWorlds.Flat(600);
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        var tileInfo = Library.Find("rwg_tile_downtown_" + TownGenerator.ShapeNames[0])!;
        var definition = new PoiGroup(new PoiGroupFile("rwg_group_town.xml", "Test",
            [new(tileInfo.Name, new(0, 41, 0), 0), new(Shop.Name, new(50, 41, 60), 0)]), Library);
        PoiGroupPlacement placed = null!;
        Assert.True(edits.Run(world, "Group", s =>
            placed = new PoiGroupPlacer(world, Library).Place(definition, 225, 225, 0, s)));
        var looseTile = new PrefabInstance { Name = tileInfo.Name, Position = new(0, 41, -150) };
        world.Prefabs.Add(looseTile);
        var sites = new List<TownSite> { new() { Built = true, Cells = [[1, 1], [2, 1]] } };
        Assert.True(edits.Run(world, "Take down town", s =>
        {
            s.TouchList(sites, site => site.Clone(), GridRect.Empty);
            Assert.Equal(1, TownSiteStage.TakeDown(world, Library, sites, null, s));
        }));
        Assert.DoesNotContain(looseTile, world.Prefabs);
        TownSiteStage.MarkBuilt(world, Library, sites);
        Assert.False(sites[0].Built);
        AssertSite(world, placed);
        Assert.NotNull(undo.Undo());
        Assert.Equal(3, world.Prefabs.Count);
    }

    private static World Slope()
    {
        var world = TestWorlds.Flat(640, roads: true, water: true);
        for (int z = 0; z < world.Size; z++)
            for (int x = 0; x < world.Size; x++)
                world.Height[x, z] = (ushort)(30 * 257 + x * 19 + z * 9 + (x * z % 67));
        return world;
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(2, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 0)]
    [InlineData(3, 1)]
    [InlineData(3, 2)]
    public void Overlapping_bands_put_back_every_grid_cell_in_any_deletion_order(int count, int deletion)
    {
        var world = Slope();
        var heights = world.Height.Data.ToArray();
        var water = world.Water!.Data.ToArray();
        var roads = world.Roads!.Data.ToArray();
        var edits = new EditRunner(new UndoStack());
        var ids = Enumerable.Range(0, count).Select(i => Place(world, edits, 135 + 145 * i, 320).Placed[0].Group!.Id).ToArray();
        var levelled = world.Height.Data.ToArray();
        for (int i = 0; i < 20; i++)
            foreach (var id in ids)
            {
                var group = new PrefabGroup(world, Library, [world.Prefabs.First(p => p.Group?.Id == id)], []);
                Assert.True(edits.Run(world, "Nudge", s => group.NudgeHeight(i < 10 ? 1 : -1, s)));
            }
        Assert.True(levelled.AsSpan().SequenceEqual(world.Height.Data));
        world.Prefabs.Reverse(); // The saved prefab order is independent of the ground edit order.
        var deletionOrder = deletion switch
        {
            0 => ids.Select(id => new[] { id }),
            1 => ids.Reverse().Select(id => new[] { id }),
            _ => [ids],
        };
        foreach (var next in deletionOrder)
        {
            var group = new PrefabGroup(world, Library, world.Prefabs.Where(p => next.Contains(p.Group!.Id)), []);
            Assert.True(edits.Run(world, "Delete", s => Assert.Null(group.Delete(s))));
        }
        Assert.Empty(world.Prefabs);
        Assert.True(heights.AsSpan().SequenceEqual(world.Height.Data));
        Assert.True(water.AsSpan().SequenceEqual(world.Water.Data));
        Assert.True(roads.AsSpan().SequenceEqual(world.Roads.Data));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public void Stage_removal_and_group_deletion_restore_height_water_and_paint(bool wilderness, bool groupFirst, bool deleteFirst)
    {
        var world = Slope();
        var heights = world.Height.Data.ToArray();
        var water = world.Water!.Data.ToArray();
        var roads = world.Roads!.Data.ToArray();
        var settings = new GeneratorSettings();
        var stages = new GeneratorStages(world, settings, new(StampLibrary.Empty, Mixer, Library, BiomeTable.Vanilla));
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        var placer = new PoiGroupPlacer(world, Library, standingWilderness: settings.PlacedWilderness);
        PoiGroupPlacement PlaceGroup()
        {
            PoiGroupPlacement result = null!;
            Assert.True(edits.Run(world, "Place", s => result = placer.Place(Definition(), 256, 256, 0, s)));
            return result;
        }
        var placed = groupFirst ? PlaceGroup() : null;
        Assert.True(edits.Run(world, "Draw road and POI", s =>
        {
            int z = groupFirst ? 211 : 256;
            var path = new RoadPath([new(70, z), new(440, z)], RoadType.Gravel, 5);
            var road = new HighwayRoad { Type = RoadType.Gravel };
            GroundCaptures.Run(captures =>
            {
                var line = RoadOp.Centreline(path.Points, RoadOp.CornerRounding(path.Type));
                new RoadLayer(world, Library, s, captures, BuildCounter.None).Lay(road, path, line, Enumerable.Repeat(48f, line.Count).ToArray());
                return road;
            });
            if (wilderness)
            {
                int x = groupFirst ? 300 : 215, cornerZ = groupFirst ? 156 : 225;
                var rect = new GridRect(x, cornerZ, x + 40, cornerZ + 60);
                var poi = new WildernessPoi { Drawn = true, Road = road, Order = 2, RoadOrder = 1,
                    GroundOrder = groupFirst ? GroupGroundEdit.NextOrder(world) : 0 };
                var position = new PrefabInstance { Name = Shop.Name, Position = new(world.GridToWorld(x), 54, world.GridToWorld(cornerZ)) };
                poi.Ground = GroundRecord.Capture(world, [rect], () => PrefabPlacer.Flatten(world, rect, 53, 0, s, library: Library));
                s.TouchList(world.Prefabs, p => p.Clone(), rect);
                world.Prefabs.Add(position);
                poi.Prefabs.Add(PlacedPrefab.Of(position));
                settings.PlacedWilderness.Add(poi);
            }
            else settings.PlacedRoads.Add(road);
        }));
        placed ??= PlaceGroup();

        var withBoth = world.Height.Data.ToArray();
        var paintWithBoth = world.Roads.Data.ToArray();
        var stage = wilderness ? GeneratorStage.Wilderness : GeneratorStage.Highways;
        var owners = new BridgeOwners([], settings.PlacedRoads);
        var selected = new PrefabGroup(world, Library, [world.Prefabs.First(p => p.Group is not null)], [],
            bridges: owners, wilderness: settings.PlacedWilderness);
        if (deleteFirst)
        {
            Assert.True(edits.Run(world, "Delete group", s => Assert.Null(selected.Delete(s))));
            Assert.Contains(world.Roads.Data, x => x == (byte)RoadType.Gravel);
            Assert.True(edits.Run(world, "Remove stage", s => stages.Remove(stage, s)));
        }
        else
        {
            Assert.False(edits.Run(world, "Cancelled removal", s =>
            {
                stages.Remove(stage, s);
                throw new OperationCanceledException();
            }));
            Assert.True(withBoth.AsSpan().SequenceEqual(world.Height.Data));
            Assert.True(paintWithBoth.AsSpan().SequenceEqual(world.Roads.Data));
            AssertSite(world, placed);

            Assert.True(edits.Run(world, "Remove stage", s => stages.Remove(stage, s)));
            AssertSite(world, placed);
            var afterStage = world.Height.Data.ToArray();
            Assert.NotNull(undo.Undo());
            Assert.True(withBoth.AsSpan().SequenceEqual(world.Height.Data));
            Assert.True(paintWithBoth.AsSpan().SequenceEqual(world.Roads.Data));
            Assert.NotNull(undo.Redo());
            Assert.True(afterStage.AsSpan().SequenceEqual(world.Height.Data));

            // A fresh blend at the same height on the original terrain gives the same band everywhere.
            var reference = Slope();
            var site = PlacedGroupSites.Site.From(placed.Placed.Select(p => PlacedGroupSites.Footprint(world, p, Library)));
            new PoiGroupPlacer(reference, Library).Level(site, placed.Ground, new HashSet<PrefabInstance>(), new EditSession("Blend", reference));
            Assert.True(reference.Height.Data.AsSpan().SequenceEqual(world.Height.Data));
            Assert.True(edits.Run(world, "Delete group", s => Assert.Null(Select(world).Delete(s))));
        }
        Assert.Empty(world.Prefabs);
        Assert.True(heights.AsSpan().SequenceEqual(world.Height.Data));
        Assert.True(water.AsSpan().SequenceEqual(world.Water.Data));
        Assert.True(roads.AsSpan().SequenceEqual(world.Roads.Data));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_newer_bridge_and_a_group_restore_their_shared_band_in_either_order(bool deleteGroupFirst)
    {
        var world = Slope();
        var heights = world.Height.Data.ToArray();
        var edits = new EditRunner(new UndoStack());
        var placed = Place(world, edits, 256, 256);
        var bridge = new PlacedBridge { Start = 310, Line = 256, Pieces = 2, GroundOrder = GroupGroundEdit.NextOrder(world) };
        List<PlacedBridge> bridges = [bridge];
        var band = new GridRect(310, 250, 330, 265);
        Assert.True(edits.Run(world, "Draw bridge bank", s => bridge.Grounds.Add(GroundRecord.Capture(world, [band], () =>
        {
            s.Touch(world.Height, band);
            for (int z = band.Z0; z < band.Z1; z++) world.Height.Row(z)[band.X0..band.X1].Fill(World.MetresToHeight(56));
        }))));
        void DeleteGroup() => Assert.True(edits.Run(world, "Delete group", s => Assert.Null(new PrefabGroup(world, Library,
            [world.Prefabs[0]], [], bridges: new BridgeOwners(bridges, null)).Delete(s))));
        void DeleteBridge() => Assert.True(edits.Run(world, "Delete bridge", s => BridgeTool.Remove(world, bridges, bridge, s, Library)));
        if (deleteGroupFirst)
        {
            DeleteGroup();
            Assert.Equal(World.MetresToHeight(56), world.Height[320, 256]);
            DeleteBridge();
        }
        else
        {
            DeleteBridge();
            AssertSite(world, placed);
            DeleteGroup();
        }
        Assert.Empty(bridges);
        Assert.True(heights.AsSpan().SequenceEqual(world.Height.Data));
    }

    [Fact]
    public void Turning_a_raised_group_keeps_its_height_and_reports_all_blockers()
    {
        var world = Slope();
        var edits = new EditRunner(new UndoStack());
        Place(world, edits, 256, 256);
        Assert.True(edits.Run(world, "Raise", s => Select(world).NudgeHeight(12, s)));
        var raised = world.Prefabs[0].Group!.Ground;
        var tile = new PrefabInstance { Name = Part.Name, Position = new(-75, 50, -110) };
        var other = new PrefabInstance { Name = Part.Name, Position = new(-67, 50, -112) };
        world.Prefabs.AddRange([tile, other]);
        var before = world.Height.Data.ToArray();
        Assert.True(edits.Run(world, "Blocked turn", s =>
        {
            var reason = Select(world).Apply(0, 0, 1, false, false, s);
            Assert.Contains(Part.Name + " and 1 more", reason);
            Assert.Contains("press Q or E", reason);
            Assert.False(s.HasChanges);
        }));
        Assert.True(before.AsSpan().SequenceEqual(world.Height.Data));
        Assert.Contains(tile, world.Prefabs);
        Assert.Contains(other, world.Prefabs);
        world.Prefabs.Remove(tile);
        world.Prefabs.Remove(other);
        Assert.True(edits.Run(world, "Turn", s => Assert.Null(Select(world).Apply(0, 0, 1, false, false, s))));
        Assert.All(world.Prefabs, p => Assert.Equal(raised, p.Group!.Ground));
    }

    [Fact]
    public void Placement_preview_and_drop_use_the_ground_under_a_raised_group()
    {
        var world = Slope();
        var edits = new EditRunner(new UndoStack());
        var initial = Place(world, edits, 256, 256);
        Assert.True(edits.Run(world, "Raise", s => Select(world).NudgeHeight(12, s)));
        var placer = new PoiGroupPlacer(world, Library);
        var plan = placer.Plan(Definition(), 256, 256, 0);
        Assert.Equal(initial.Ground, plan.Ground);
        Assert.Equal(2, plan.Replaced.Count);
        Assert.Equal(initial.Ground, placer.Plan(Definition(), 257, 256, 0).Ground);
        Assert.True(edits.Run(world, "Replace", s =>
            Assert.Equal(plan.Ground, placer.Place(Definition(), 256, 256, 0, s).Ground)));
    }

    [Fact]
    public void Group_selection_can_capture_the_stable_prefab_list_during_a_stage()
    {
        var world = Slope();
        var edits = new EditRunner(new UndoStack());
        var placed = Place(world, edits, 256, 256);
        world.Prefabs.Add(new PrefabInstance { Name = Part.Name, Position = placed.Placed[0].Position });
        world.HoldShownPrefabs();
        world.Prefabs.Clear();
        try
        {
            var group = new PrefabGroup(world, Library, [world.ShownPrefabs[0]], [], shown: true);
            Assert.Equal(3, group.Layout(0, 0, 0).Prefabs.Count);
        }
        finally { world.ShowLivePrefabs(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Loose_parts_in_a_group_move_or_paste_read_the_finished_band(bool paste)
    {
        var world = Slope();
        var edits = new EditRunner(new UndoStack());
        var placed = Place(world, edits, 140, 256);
        var loose = new PrefabInstance { Name = Part.Name, Position = new(-102, 1, -65) };
        var cells = PrefabPlacer.Footprint(world, loose, Library);
        loose.Position = loose.Position with { Y = PrefabPlacer.PrefabY(Part, PrefabPlacer.MedianGround(world, cells)) };
        world.Prefabs.Add(loose);
        var selected = new[] { placed.Placed[0], loose };
        var source = new PrefabGroup(world, Library, selected, []);
        var selection = paste ? PrefabClipboard.Capture(world, Library, selected, [], _ => false, out _)
            .PreparePaste(world, Library, _ => false, out _) : source;
        var origin = source.DeltaTo(0, 0);
        // The destination slopes much more steeply across the band's width.
        for (int z = 160; z < 335; z++)
            for (int x = 330; x < 579; x++)
                world.Height[x, z] = World.MetresToHeight(50 + (x - 330) * 0.18f);
        const int dx = 285;
        Assert.True(edits.Run(world, "Land selection", s =>
        {
            if (paste) Assert.Null(selection.Paste(dx - origin.X, -origin.Z, 0, false, s).Problem);
            else Assert.Null(selection.Apply(dx, 0, 0, false, true, s));
        }));
        var landed = Assert.Single(world.Prefabs, p => p.Name == Part.Name && p.Position.X == -102 + dx);
        var landedCells = PrefabPlacer.Footprint(world, landed, Library);
        Assert.Equal(PrefabPlacer.PrefabY(Part, PrefabPlacer.MedianGround(world, landedCells)), landed.Position.Y);
    }

    [Fact]
    public void Terrain_blend_uses_the_larger_cut_or_fill_on_asymmetric_relief()
    {
        var world = TestWorlds.Flat(640, 130);
        var site = PlacedGroupSites.Site.From([new GridRect(240, 240, 300, 300)]);
        world.Height[242, 242] = World.MetresToHeight(160);
        world.Height[250, 250] = World.MetresToHeight(115);
        var placer = new PoiGroupPlacer(world, Library);
        Assert.Equal(320, placer.TerrainBlend(site, 80));
        Assert.Equal(260, placer.TerrainBlend(site, 180));
    }

    [Fact]
    public void Water_cleared_in_the_band_is_restored_after_a_project_round_trip()
    {
        var world = TestWorlds.Flat(512, 35, water: true);
        // Equal site area on either side of the shore gives the group a height between both.
        for (int z = 0; z < world.Size; z++)
            for (int x = 0; x < world.Size; x++)
                if (x < 256) world.Water![x, z] = 39;
                else world.Height[x, z] = World.MetresToHeight(61);
        var beforeWater = world.Water!.Data.ToArray();
        var beforeHeight = world.Height.Data.ToArray();
        var edits = new EditRunner(new UndoStack());
        Place(world, edits, 256, 256);
        Assert.Equal(0, world.Water[190, 256]);
        Assert.Equal(39, world.Water[150, 256]);

        using var file = new TempProject();
        ProjectStore.Save(world, file.Path);
        var loaded = ProjectStore.Load(file.Path, out _);
        Assert.True(edits.Run(loaded, "Delete group", s => Assert.Null(Select(loaded).Delete(s))));
        Assert.True(beforeHeight.AsSpan().SequenceEqual(loaded.Height.Data));
        Assert.True(beforeWater.AsSpan().SequenceEqual(loaded.Water!.Data));
    }

    private sealed class TempProject : IDisposable
    {
        private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("mapeditor-group-");
        internal string Path => System.IO.Path.Combine(_folder.FullName, "group.7dmap");
        public void Dispose() => _folder.Delete(recursive: true);
    }

    [Theory]
    [InlineData(true, false, "A road in this road plan crosses a placed POI group. Make a new road plan, or move the group.")]
    [InlineData(false, false, "A bridge in this road plan crosses a placed POI group. Make a new road plan, or move the group.")]
    [InlineData(false, true, "A bridge that you added or changed crosses a placed POI group. Move the group, or select the bridge and move or remove it.")]
    public async Task A_saved_crossing_through_a_group_is_refused(bool withApproach, bool pinned, string expected)
    {
        var world = Slope();
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        var deck = Shop with { Name = BridgeOp.Tile };
        var end = deck with { Name = BridgeOp.End };
        var library = PrefabLibrary.Of([Shop, deck, end]);
        Place(world, edits, 256, 256);
        RoadPlanPoint[] points = [new(160, 256), new(240, 256)];
        var crossing = new PlannedRoad(HighwayKind.Bridge, [], [], false, false, new(false, 256, 240, 2, 48), 1, Pinned: pinned);
        var approach = new PlannedRoad(HighwayKind.Highway, [.. points], [.. points], false, false, Crossing: 1);
        var settings = new GeneratorSettings { RoadPlan = new(42, false, withApproach ? [crossing, approach] : [crossing], [], []) };
        var generator = new GeneratorStages(world, settings, new(StampLibrary.Empty, Mixer, library, BiomeTable.Vanilla));
        Exception? error = null;
        edits.Failed += (_, e) => error = e.Error;
        var ground = world.Height.Data.ToArray();
        string? lastEdit = undo.UndoName;
        // In the background, as Build roads runs: the refusal must not arrive wrapped.
        Assert.False(await edits.RunInBackgroundAsync(world, "Build saved plan", s => generator.Highways(s),
            cancel: TestContext.Current.CancellationToken));
        Assert.Equal(expected, Assert.IsType<EditRefusedException>(error).Message);
        Assert.Equal(lastEdit, undo.UndoName);
        Assert.NotNull(settings.RoadPlan);
        Assert.Empty(settings.PlacedRoads);
        Assert.All(world.Roads!.Data, x => Assert.Equal(0, x));
        Assert.True(ground.AsSpan().SequenceEqual(world.Height.Data));
    }

    [Fact]
    public void Edits_that_a_group_blocks_are_refused_with_the_reason()
    {
        var world = TestWorlds.Flat(512);
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        var piece = Place(world, edits, 256, 256).Placed[0];
        var end = Shop with { Name = BridgeOp.End };
        var kit = BridgeKit.From(PrefabLibrary.Of([Shop, Shop with { Name = BridgeOp.Tile }, end]))!;
        Exception? error = null;
        edits.Failed += (_, e) => error = e.Error;
        string? lastEdit = undo.UndoName;

        Refused("Delete", s => PrefabPlacer.Delete(world, Library, piece, s),
            "shop is part of a placed POI group. Ungroup or delete Test first.");
        Refused("Bridge", s => BridgeTool.Place(world, kit, new BridgeLine(false, 256, 240, 2), 48, s),
            "The bridge would overlap a placed POI group. Place it somewhere else, or move the group.");
        Refused("Place", s => new PoiGroupPlacer(world, Library).Place(Definition(), 0, 0, 0, s),
            "The group would put a prefab outside the map. Place the group somewhere else.");

        void Refused(string name, Action<EditSession> change, string reason)
        {
            error = null;
            Assert.False(edits.Run(world, name, change));
            Assert.Equal(reason, Assert.IsType<EditRefusedException>(error).Message);
            Assert.Equal(lastEdit, undo.UndoName);
        }
    }

    [Theory]
    [InlineData("raise")]
    [InlineData("move")]
    [InlineData("delete")]
    public void Editing_a_group_leaves_no_step_beside_a_road_or_POI_added_by_hand(string edit)
    {
        var world = Ramp(640, 40);
        var edits = new EditRunner(new UndoStack());
        var placed = Place(world, edits, 256, 256);
        int left = PlacedGroupSites.Read(world, Library).Areas.Max(r => r.X1);
        Assert.True(edits.Run(world, "Road", s => RoadOp.Draw(world,
            new RoadPath([new(left - 2, 256), new(480, 256)], RoadType.Gravel, 4), s, null, Library)));
        var poi = new GridRect(left + 10, 280, left + 50, 340);
        Assert.True(edits.Run(world, "POI", s => PrefabPlacer.Place(world, Shop, new(world.GridToWorld(poi.X0),
            PrefabPlacer.MedianGround(world, poi), world.GridToWorld(poi.Z0), 0), true, s, false, Library)));
        var pad = Heights(world, poi);
        var band = new GridRect(left - 6, 200, left + 80, 360);
        float steepest = Steepest(world, band);

        Assert.True(edits.Run(world, edit, s =>
        {
            var group = Select(world);
            if (edit == "raise") group.NudgeHeight(1, s);
            else if (edit == "delete") Assert.Null(group.Delete(s));
            else Assert.Null(group.Apply(0, -170, 0, true, true, s));
        }));
        Assert.Equal(pad, Heights(world, poi));
        Assert.InRange(Steepest(world, band), 0, steepest + 0.2f);
        if (edit != "raise") return;
        // The road still meets the site.
        Assert.Equal((placed.Ground + 1) * 257, world.Height[left - 1, 256]);
        Assert.InRange(world.Height[left, 256], (placed.Ground + 1) * 257, (placed.Ground + 1) * 257 + 60);
    }

    [Fact]
    public void Blend_keeps_off_a_road_that_was_there_first_also_when_the_group_is_raised()
    {
        var world = Ramp(640, 25);
        var edits = new EditRunner(new UndoStack());
        Assert.True(edits.Run(world, "Road", s => RoadOp.Draw(world,
            new RoadPath([new(330, 100), new(330, 420)], RoadType.Gravel, 4), s, null, Library)));
        var road = new GridRect(329, 150, 331, 350);
        var before = Heights(world, road);
        Place(world, edits, 256, 256);
        Assert.Equal(before, Heights(world, road));
        for (int i = 0; i < 3; i++) Assert.True(edits.Run(world, "Raise", s => Select(world).NudgeHeight(1, s)));
        Assert.Equal(before, Heights(world, road));
    }

    [Theory]
    [InlineData("raise")]
    [InlineData("move")]
    [InlineData("delete")]
    public void Editing_a_group_leaves_no_step_beside_a_newer_highway_and_removing_both_restores_the_ground(string edit)
    {
        var world = Ramp(640, 25);
        var original = world.Height.Data.ToArray();
        var settings = new GeneratorSettings();
        var stages = new GeneratorStages(world, settings, new(StampLibrary.Empty, Mixer, Library, BiomeTable.Vanilla));
        var edits = new EditRunner(new UndoStack());
        var placed = Place(world, edits, 256, 256);
        Assert.True(edits.Run(world, "Road", s => DrawHighway(world, s, settings, 211, placed.Ground)));
        var band = new GridRect(215, 170, 300, 222);
        float steepest = Steepest(world, band);
        PrefabGroup Group() => new(world, Library, [world.Prefabs[0]], [], bridges: new BridgeOwners([], settings.PlacedRoads),
            wilderness: settings.PlacedWilderness);

        Assert.True(edits.Run(world, edit, s =>
        {
            if (edit == "raise") Group().NudgeHeight(1, s);
            else if (edit == "delete") Assert.Null(Group().Delete(s));
            else Assert.Null(Group().Apply(0, 250, 0, true, true, s));
        }));
        Assert.InRange(Steepest(world, band), 0, steepest + 0.2f);

        Assert.True(edits.Run(world, "Remove highways", s => stages.Remove(GeneratorStage.Highways, s)));
        if (edit != "delete") Assert.True(edits.Run(world, "Delete", s => Assert.Null(Group().Delete(s))));
        Assert.True(original.AsSpan().SequenceEqual(world.Height.Data));
        Assert.All(world.Roads!.Data, x => Assert.Equal(0, x));
    }

    [Theory]
    [InlineData("delete")]
    [InlineData("rebuild")]
    public void Editing_a_tool_bridge_beside_a_group_keeps_the_ground_of_newer_highways(string edit)
    {
        var world = Ramp(640, 19);
        var original = world.Height.Data.ToArray();
        var settings = new GeneratorSettings();
        List<PlacedBridge> bridges = [];
        var stages = new GeneratorStages(world, settings, new(StampLibrary.Empty, Mixer, Library, BiomeTable.Vanilla), bridges);
        var edits = new EditRunner(new UndoStack());
        Place(world, edits, 256, 256);
        Assert.True(edits.Run(world, "Road", s => DrawHighway(world, s, settings, 211, 48)));
        var bridge = new PlacedBridge { Start = 310, Line = 270, Pieces = 2, GroundOrder = GroupGroundEdit.NextOrder(world) };
        var band = new GridRect(310, 262, 330, 278);
        Assert.True(edits.Run(world, "Bridge", s =>
        {
            s.TouchList(bridges, b => b.Clone(), band);
            bridge.Grounds.Add(GroundRecord.Capture(world, [band], () =>
            {
                s.Touch(world.Height, band);
                for (int z = band.Z0; z < band.Z1; z++) world.Height.Row(z)[band.X0..band.X1].Fill(World.MetresToHeight(56));
            }));
            bridges.Add(bridge);
        }));
        Assert.True(edits.Run(world, "Edit bridge", s =>
        {
            if (edit == "delete") BridgeTool.Remove(world, bridges, bridge, s, Library, settings);
            else BridgeTool.RebuildEvery(world, null, bridges, s, generator: settings); // Without a kit it only comes down.
        }));
        Assert.Empty(bridges);
        Assert.True(edits.Run(world, "Remove highways", s => stages.Remove(GeneratorStage.Highways, s)));
        Assert.True(edits.Run(world, "Delete group", s => Assert.Null(Select(world).Delete(s))));
        Assert.True(original.AsSpan().SequenceEqual(world.Height.Data));
    }

    [Fact]
    public void Turning_a_group_keeps_the_wide_band_of_a_terrain_run()
    {
        var world = TestWorlds.Flat(1024, 115, water: true, roads: true);
        world.Biomes = new IndexedLayer(new Grid<byte>(128, 128), [BiomeLayout.ForestColor]);
        var edits = new EditRunner(new UndoStack());
        Place(world, edits, 512, 512);
        var settings = new GeneratorSettings { Terrain = { BaseHeight = 40, Edges = [EdgeStyle.None, EdgeStyle.None, EdgeStyle.None, EdgeStyle.None] } };
        var stages = new GeneratorStages(world, settings, new(StampLibrary.Empty, Mixer, Library, BiomeTable.Vanilla));
        Assert.True(edits.Run(world, "Terrain", s => stages.Terrain(s)));
        var all = new GridRect(0, 0, world.Size, world.Size);
        int blend = world.Prefabs[0].Group!.Blend;
        float steepest = Steepest(world, all);
        Assert.True(edits.Run(world, "Turn", s => Assert.Null(Select(world).Apply(0, 0, 1, true, false, s))));
        Assert.Equal(115, world.Prefabs[0].Group!.Ground);
        Assert.Equal(blend, world.Prefabs[0].Group!.Blend);
        Assert.InRange(Steepest(world, all), 0, steepest + 0.05f);
    }

    [Fact]
    public void Groups_that_change_places_in_a_turn_take_the_ground_they_land_on()
    {
        var world = Ramp(1200, 25);
        var edits = new EditRunner(new UndoStack());
        int low = Place(world, edits, 200, 600).Ground, high = Place(world, edits, 1000, 600).Ground;
        Assert.True(edits.Run(world, "Turn", s => Assert.Null(
            new PrefabGroup(world, Library, world.Prefabs.ToList(), []).Apply(0, 0, 2, true, false, s))));
        foreach (var p in world.Prefabs)
            Assert.InRange(p.Group!.Ground, (world.WorldToGrid(p.Position.X) < 600 ? low : high) - 1, (world.WorldToGrid(p.Position.X) < 600 ? low : high) + 1);
    }

    [Fact]
    public void Wide_band_eases_beside_a_prefab_that_stays()
    {
        var world = TestWorlds.Flat(1024, 40);
        var tile = new PrefabInstance { Name = Tile.Name, Position = new(world.GridToWorld(620), 41, world.GridToWorld(440)) };
        world.Prefabs.Add(tile);
        var site = new PlacedGroupSites.Site(new GridRect(400, 460, 500, 560),
            [.. Enumerable.Range(0, 100).Select(z => new SiteRun(z, 0, 100))]);
        new PoiGroupPlacer(world, Library).Level(site, 60, new HashSet<PrefabInstance>(), new EditSession("Level", world), blend: 300);
        Assert.Equal(40 * 257, world.Height[620, 500]);
        Assert.InRange(Steepest(world, new GridRect(560, 440, 625, 580)), 0, 0.6f);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Deleting_a_group_in_a_lake_keeps_a_newer_road_or_POI_dry_until_it_comes_down(bool poi)
    {
        var world = TestWorlds.Flat(640, 40, roads: true, water: true);
        world.Water!.Data.AsSpan().Fill(45);
        var heights = world.Height.Data.ToArray();
        var water = world.Water.Data.ToArray();
        var settings = new GeneratorSettings();
        var stages = new GeneratorStages(world, settings, new(StampLibrary.Empty, Mixer, Library, BiomeTable.Vanilla));
        var edits = new EditRunner(new UndoStack());
        Place(world, edits, 256, 256);
        Assert.True(edits.Run(world, "Raise", s => Select(world).NudgeHeight(15, s)));
        var rect = new GridRect(320, 230, 360, 290);
        Assert.True(edits.Run(world, "Build", s =>
        {
            if (!poi)
            {
                DrawHighway(world, s, settings, 211, 52);
                return;
            }
            var shop = new PrefabInstance { Name = Shop.Name, Position = new(world.GridToWorld(rect.X0), 52, world.GridToWorld(rect.Z0)) };
            var placed = new WildernessPoi { Drawn = true, Order = 1, GroundOrder = GroupGroundEdit.NextOrder(world), Prefabs = { PlacedPrefab.Of(shop) } };
            placed.Ground = GroundRecord.Capture(world, [rect], () => PrefabPlacer.Flatten(world, rect, 51, 0, s, library: Library));
            s.TouchList(world.Prefabs, p => p.Clone(), rect);
            world.Prefabs.Add(shop);
            settings.PlacedWilderness.Add(placed);
        }));
        // Water on ground more than half a metre above it.
        int Flooded(GridRect r) => Enumerable.Range(r.Z0, r.Z1 - r.Z0).Sum(z => Enumerable.Range(r.X0, r.X1 - r.X0)
            .Count(x => world.Water[x, z] > 0 && World.HeightToMetres(world.Height[x, z]) - 0.5f > world.Water[x, z]));
        var near = poi ? new GridRect(290, 200, 400, 330) : new GridRect(200, 150, 320, 270);
        int before = Flooded(near);
        Assert.True(edits.Run(world, "Delete group", s => Assert.Null(new PrefabGroup(world, Library,
            [world.Prefabs.First(p => p.Group is not null)], [], bridges: new BridgeOwners([], settings.PlacedRoads),
            wilderness: settings.PlacedWilderness).Delete(s))));
        Assert.InRange(Flooded(near), 0, before);
        Assert.True(edits.Run(world, "Remove", s => stages.Remove(poi ? GeneratorStage.Wilderness : GeneratorStage.Highways, s)));
        Assert.True(heights.AsSpan().SequenceEqual(world.Height.Data));
        Assert.True(water.AsSpan().SequenceEqual(world.Water.Data));
    }

    [Fact]
    public void A_bridge_ramp_that_touches_a_group_leaves_no_pillar_when_both_are_gone()
    {
        var world = Ramp(640, 19);
        var original = world.Height.Data.ToArray();
        var edits = new EditRunner(new UndoStack());
        Place(world, edits, 256, 256);
        Assert.True(edits.Run(world, "Raise", s => Select(world).NudgeHeight(10, s)));
        int right = PlacedGroupSites.Read(world, Library).Areas.Max(r => r.X1);
        // The bridge's ramp reaches into the site, which its road drawing left alone.
        var bridge = new PlacedBridge { Start = right + 20, Line = 256, Pieces = 2, StartRampLength = 20, GroundOrder = GroupGroundEdit.NextOrder(world) };
        List<PlacedBridge> bridges = [bridge];
        var ramp = new GridRect(right, 250, right + 20, 262);
        Assert.True(edits.Run(world, "Ramp", s => bridge.Grounds.Add(GroundRecord.Capture(world, [ramp], () =>
        {
            s.Touch(world.Height, ramp);
            for (int z = ramp.Z0; z < ramp.Z1; z++) world.Height.Row(z)[ramp.X0..ramp.X1].Fill(World.MetresToHeight(60));
        }))));
        Assert.Contains(new BridgeOwners(bridges, null).Areas(world, Library), r => r.X0 < right);
        Assert.True(edits.Run(world, "Delete group", s => Assert.Null(new PrefabGroup(world, Library,
            [world.Prefabs[0]], [], bridges: new BridgeOwners(bridges, null)).Delete(s))));
        Assert.True(edits.Run(world, "Delete bridge", s => BridgeTool.Remove(world, bridges, bridge, s, Library)));
        Assert.True(original.AsSpan().SequenceEqual(world.Height.Data));
    }

    [Theory]
    [InlineData("POI")]
    [InlineData("POI road")]
    [InlineData("highway")]
    [InlineData("bridge")]
    public void Ungrouped_site_stays_level_and_dry_when_what_was_under_it_comes_down(string under)
    {
        // The old item levelled dry land out of a lake, at the height the group levels to as well.
        var world = TestWorlds.Flat(512, 38, roads: true, water: true);
        world.Water!.Data.AsSpan().Fill(39);
        var edits = new EditRunner(new UndoStack());
        var area = new GridRect(150, 150, 360, 360);
        byte[] ground = [];
        Assert.True(edits.Run(world, "Level", s =>
        {
            s.Touch(world.Height, area);
            s.Touch(world.Water, area);
            ground = GroundRecord.Capture(world, [area], () =>
            {
                for (int z = area.Z0; z < area.Z1; z++) world.Height.Row(z)[area.X0..area.X1].Fill(World.MetresToHeight(40));
            });
            for (int z = area.Z0; z < area.Z1; z++) world.Water.Row(z)[area.X0..area.X1].Clear();
            ground = GroundRecord.AddWater(ground, Enumerable.Range(area.Z0, area.Z1 - area.Z0).Select(z => new GroundRecord.GroundRun(6, z,
                area.X0, area.X1 - area.X0, [.. Enumerable.Range(0, 2 * (area.X1 - area.X0)).Select(i => i % 2 == 0 ? 39 : 0)])));
        }));
        List<WildernessPoi> pois = [];
        List<HighwayRoad> roads = [];
        List<PlacedBridge> bridges = [];
        if (under == "POI") pois.Add(new() { Drawn = true, Ground = ground });
        else if (under == "POI road") pois.Add(new() { Drawn = true, Road = new() { Ground = ground } });
        else if (under == "highway") roads.Add(new() { Ground = ground });
        else bridges.Add(new() { Start = 20, Line = 20, Pieces = 2, Grounds = [ground] });
        byte[] Record() => pois is [var poi] ? poi.Road?.Ground ?? poi.Ground : roads is [var road] ? road.Ground : bridges[0].Grounds[0];
        var owners = new BridgeOwners(bridges, roads);
        PoiGroupPlacement placed = null!;
        Assert.True(edits.Run(world, "Place", s => placed = new PoiGroupPlacer(world, Library, bridges: owners, standingWilderness: pois)
            .Place(Definition(), 256, 256, 0, s)));
        Assert.Equal(40, placed.Ground);
        var site = PlacedGroupSites.Read(world, Library).Areas.ToArray();
        var before = Record();

        var history = new UndoStack();
        var runner = new EditRunner(history);
        void Ungroup() => Assert.True(runner.Run(world, "Ungroup", s => new PrefabGroup(world, Library, [world.Prefabs[0]], [],
            bridges: owners, wilderness: pois).Ungroup(s)));
        Ungroup();
        Assert.NotEqual(before, Record());
        Assert.NotNull(history.Undo());
        Assert.Equal(before, Record());
        Assert.All(world.Prefabs, p => Assert.NotNull(p.Group));
        Assert.NotNull(history.Redo());
        Assert.All(world.Prefabs, p => Assert.Null(p.Group));

        Assert.True(runner.Run(world, "Take down", s =>
        {
            if (pois.Count > 0) WildernessStage.TakeDown(world, pois, s);
            else if (roads.Count > 0) HighwayStage.TakeDown(world, roads, s, Library);
            else BridgeTool.Remove(world, bridges, bridges[0], s, Library);
        }));
        foreach (var row in site)
            for (int x = row.X0; x < row.X1; x++)
            {
                Assert.Equal(40 * 257, world.Height[x, row.Z0]);
                Assert.Equal(0, world.Water[x, row.Z0]);
            }
        // Away from the site the old ground and water come back.
        Assert.Equal(38 * 257, world.Height[area.X0, area.Z0]);
        Assert.Equal(39, world.Water[area.X0, area.Z0]);
    }

    private static World Ramp(int size, int rise)
    {
        var world = TestWorlds.Flat(size, roads: true, water: true);
        for (int z = 0; z < size; z++)
            for (int x = 0; x < size; x++) world.Height[x, z] = (ushort)(30 * 257 + x * rise);
        return world;
    }

    private static void DrawHighway(World world, EditSession session, GeneratorSettings settings, int z, float level)
    {
        var path = new RoadPath([new(70, z), new(440, z)], RoadType.Gravel, 5);
        var road = new HighwayRoad { Type = RoadType.Gravel };
        GroundCaptures.Run(captures =>
        {
            var line = RoadOp.Centreline(path.Points, RoadOp.CornerRounding(path.Type));
            new RoadLayer(world, Library, session, captures, BuildCounter.None).Lay(road, path, line, Enumerable.Repeat(level, line.Count).ToArray());
            return road;
        });
        settings.PlacedRoads.Add(road);
    }

    private static ushort[] Heights(World world, GridRect rect) =>
        [.. Enumerable.Range(rect.Z0, rect.Z1 - rect.Z0).SelectMany(z => world.Height.Row(z)[rect.X0..rect.X1].ToArray())];

    /// <summary>The largest height change between neighbouring cells, in metres.</summary>
    private static float Steepest(World world, GridRect rect)
    {
        int most = 0;
        for (int z = rect.Z0; z < rect.Z1 - 1; z++)
            for (int x = rect.X0; x < rect.X1 - 1; x++)
                most = Math.Max(most, Math.Max(Math.Abs(world.Height[x + 1, z] - world.Height[x, z]), Math.Abs(world.Height[x, z + 1] - world.Height[x, z])));
        return most / 257f;
    }

    private static void AssertSite(World world, PoiGroupPlacement placed)
    {
        Assert.Equal(placed.Placed.Select(p => (p.Name, p.Position, p.Rotation)),
            world.Prefabs.Where(p => p.Group is not null).Select(p => (p.Name, p.Position, p.Rotation)));
        var sites = PlacedGroupSites.Read(world, Library);
        Assert.False(sites.IsEmpty);
        foreach (var area in sites.Areas)
            for (int z = area.Z0; z < area.Z1; z++)
                for (int x = area.X0; x < area.X1; x++)
                    Assert.Equal(placed.Ground * 257, world.Height[x, z]);
    }
}
