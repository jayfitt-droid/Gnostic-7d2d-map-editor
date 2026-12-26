using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Rendering;

namespace MapEditor.Core.Tests;

/// <summary>Edits as transactions: a failed edit leaves the world as it was, and undo covers added layers and colours.</summary>
public sealed class EditTransactionTests
{
    private const int Size = 512;

    private static World WorldWithHouse()
    {
        var world = TestWorlds.Flat(Size);
        world.Prefabs.Add(new PrefabInstance { Name = "house_01", Position = new Int3(0, 40, 0) });
        return world;
    }

    private static readonly RoadPath Road = new([new(100, 200), new(400, 200)], RoadType.Gravel, 4.5f, Grade: true);

    private static (EditRunner Runner, UndoStack Undo, List<EditFailedEventArgs> Failures, List<EditSession> Commits) Runner()
    {
        var undo = new UndoStack();
        var runner = new EditRunner(undo);
        var failures = new List<EditFailedEventArgs>();
        var commits = new List<EditSession>();
        runner.Failed += (_, e) => failures.Add(e);
        runner.Committed += (_, s) => commits.Add(s);
        return (runner, undo, failures, commits);
    }

    [Fact]
    public async Task Every_edit_raises_Started_before_it_changes_the_world()
    {
        var world = WorldWithHouse();
        var (runner, _, _, _) = Runner();
        var seen = new List<ushort>();
        runner.Started += (_, _) => seen.Add(world.Height[10, 10]);

        Assert.True(runner.Run(world, "Raise", s => { s.Touch(world.Height, new GridRect(0, 0, 64, 64)); world.Height[10, 10] += 257; }));
        await runner.RunInBackgroundAsync(world, "Raise", s => { s.Touch(world.Height, new GridRect(0, 0, 64, 64)); world.Height[10, 10] += 257; }, cancel: TestContext.Current.CancellationToken);
        var stroke = runner.Begin(world, "Stroke");
        runner.Commit(stroke);

        Assert.Equal([World.MetresToHeight(40), World.MetresToHeight(41), World.MetresToHeight(42)], seen);
    }

    /// <summary>State outside the world, as the generator's Done marks and status are (#15).</summary>
    private sealed class Bookkeeping
    {
        public string Status = "Not run yet.";

        public void Touch(EditSession session) => session.TouchState(this, () => Status, s => Status = (string)s!);
    }

    [Fact]
    public void Build_World_step_is_marked_when_undone_and_redone()
    {
        var world = WorldWithHouse();
        var (runner, undo, _, _) = Runner();

        Assert.True(runner.Run(world, "Raise", s => { s.Touch(world.Height, new GridRect(0, 0, 10, 10)); world.Height[0, 0] = 1; }));
        Assert.True(runner.Run(world, "Build World", s =>
        {
            s.BuildsWorld = true;
            s.Touch(world.Height, new GridRect(0, 0, 10, 10));
            world.Height[1, 1] = 2;
        }));
        Assert.False(undo.RedoBuildsWorld);

        Assert.True(undo.Undo()!.BuildsWorld);
        Assert.True(undo.RedoBuildsWorld);
        Assert.Equal("Build World", undo.RedoName);

        Assert.True(undo.Redo()!.BuildsWorld);
        Assert.False(undo.RedoBuildsWorld);

        Assert.True(undo.Undo()!.BuildsWorld);
        Assert.False(undo.Undo()!.BuildsWorld);
        Assert.False(undo.RedoBuildsWorld);
    }

    [Fact]
    public async Task State_touched_before_a_stage_is_undone_and_redone_with_it()
    {
        var world = WorldWithHouse();
        var state = new Bookkeeping();
        var (runner, undo, _, _) = Runner();

        // As a stage does: the state is saved on the calling thread, the ground changes in the background, and the
        // status is set after the run.
        await runner.RunInBackgroundAsync(world, "Stage", s =>
        {
            s.Touch(world.Height, new GridRect(0, 0, 10, 10));
            world.Height[0, 0] = 1;
        }, state.Touch, TestContext.Current.CancellationToken);
        state.Status = "Done.";

        undo.Undo();
        Assert.Equal("Not run yet.", state.Status);
        Assert.Equal(World.MetresToHeight(40), world.Height[0, 0]);
        undo.Redo();
        Assert.Equal("Done.", state.Status);
        Assert.Equal(1, world.Height[0, 0]);
    }

    [Fact]
    public void State_alone_is_not_a_change_and_a_failed_edit_puts_it_back()
    {
        var world = WorldWithHouse();
        var state = new Bookkeeping();
        var (runner, undo, failures, _) = Runner();

        // Nothing in the world changed: no undo step for the state alone.
        Assert.True(runner.Run(world, "Nothing", state.Touch));
        Assert.False(undo.CanUndo);

        Assert.False(runner.Run(world, "Fails", s =>
        {
            state.Touch(s);
            state.Status = "Half done.";
            throw new InvalidOperationException("boom");
        }));
        Assert.Equal("Not run yet.", state.Status);
        Assert.Single(failures);
    }

    [Fact]
    public async Task A_background_edit_commits_once_or_rolls_back_on_cancel()
    {
        var world = WorldWithHouse();
        var height = (ushort[])world.Height.Data.Clone();
        var (runner, undo, failures, commits) = Runner();
        var all = new GridRect(0, 0, Size, Size);

        Assert.False(await runner.RunInBackgroundAsync(world, "Cancelled", s =>
        {
            s.Touch(world.Height, all);
            Array.Fill(world.Height.Data, World.MetresToHeight(90));
            throw new OperationCanceledException();
        }, cancel: TestContext.Current.CancellationToken));
        Assert.Equal(height, world.Height.Data);
        Assert.IsType<OperationCanceledException>(Assert.Single(failures).Error);
        Assert.False(undo.CanUndo);

        Assert.True(await runner.RunInBackgroundAsync(world, "Raise all", s =>
        {
            s.Touch(world.Height, all);
            Array.Fill(world.Height.Data, World.MetresToHeight(90));
        }, cancel: TestContext.Current.CancellationToken));
        Assert.Equal("Raise all", Assert.Single(commits).Name);
        undo.Undo();
        Assert.Equal(height, world.Height.Data);
    }

    [Fact]
    public async Task A_background_edit_rolls_back_if_finish_fails()
    {
        var world = WorldWithHouse();
        var original = world.Height[0, 0];
        var state = new Bookkeeping();
        var (runner, undo, failures, commits) = Runner();

        Assert.False(await runner.RunInBackgroundAsync(world, "Raise", s =>
        {
            s.Touch(world.Height, new GridRect(0, 0, 1, 1));
            world.Height[0, 0]++;
        }, cancel: TestContext.Current.CancellationToken, finish: s =>
        {
            state.Touch(s);
            state.Status = "Done.";
            throw new InvalidOperationException("Finish failed.");
        }));

        Assert.Equal(original, world.Height[0, 0]);
        Assert.Equal("Not run yet.", state.Status);
        Assert.IsType<InvalidOperationException>(Assert.Single(failures).Error);
        Assert.Empty(commits);
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public async Task The_map_reads_the_prefabs_from_before_while_a_background_edit_changes_them()
    {
        var world = WorldWithHouse();
        world.Prefabs.Add(new PrefabInstance { Name = "a" });
        int before = world.Prefabs.Count;
        var (runner, _, _, _) = Runner();
        int shownDuring = -1;
        Assert.True(await runner.RunInBackgroundAsync(world, "Add", s =>
        {
            s.TouchList(world.Prefabs, p => p.Clone(), GridRect.Empty);
            world.Prefabs.Add(new PrefabInstance { Name = "b" });
            shownDuring = world.ShownPrefabs.Count;
        }, cancel: TestContext.Current.CancellationToken));
        Assert.Equal(before, shownDuring);
        Assert.Equal(before + 1, world.ShownPrefabs.Count);
    }

    [Fact]
    public void A_failed_edit_is_rolled_back_whole()
    {
        var world = WorldWithHouse();
        var height = (ushort[])world.Height.Data.Clone();
        var (runner, undo, failures, commits) = Runner();

        bool ok = runner.Run(world, "Broken", session =>
        {
            RoadOp.Draw(world, Road, session); // adds the roads layer and grades the ground
            session.TouchList(world.Prefabs, p => p.Clone(), GridRect.Empty);
            world.Prefabs.Clear();
            throw new InvalidOperationException("boom");
        });

        Assert.False(ok);
        Assert.Null(world.Roads);
        Assert.Equal(height, world.Height.Data);
        Assert.Single(world.Prefabs);
        Assert.False(undo.CanUndo);
        Assert.Empty(commits);
        Assert.Equal("boom", Assert.Single(failures).Error.Message);
    }

    [Fact]
    public void An_unexpected_InvalidOperationException_is_not_a_refusal()
    {
        var world = WorldWithHouse();
        world.Prefabs.Clear();
        var (runner, _, failures, _) = Runner();

        Assert.False(runner.Run(world, "Broken", _ => world.Prefabs.Single()));

        var error = Assert.Single(failures).Error;
        Assert.IsAssignableFrom<InvalidOperationException>(error);
        Assert.IsNotType<EditRefusedException>(error);
    }

    [Fact]
    public void A_stroke_failing_partway_rolls_back_its_earlier_dabs()
    {
        var world = WorldWithHouse();
        var height = (ushort[])world.Height.Data.Clone();
        var (runner, undo, failures, _) = Runner();
        var settings = new BrushSettings(BrushMode.Raise, 30, 1, 0);

        var stroke = runner.Begin(world, "Raise");
        Assert.True(runner.Step(stroke, s => TerrainBrush.Dab(world.Height, 100, 100, settings, s, null)));
        Assert.True(runner.Step(stroke, s => TerrainBrush.Dab(world.Height, 200, 100, settings, s, null)));
        Assert.NotEqual(height, world.Height.Data);
        Assert.False(runner.Step(stroke, s =>
        {
            TerrainBrush.Dab(world.Height, 300, 100, settings, s, null);
            throw new InvalidOperationException("boom");
        }));

        Assert.Equal(height, world.Height.Data);
        Assert.False(undo.CanUndo);
        Assert.Single(failures);
    }

    [Fact]
    public void Undoing_the_first_road_removes_the_roads_layer_and_redo_brings_it_back()
    {
        var world = WorldWithHouse();
        var (runner, undo, _, commits) = Runner();

        Assert.True(runner.Run(world, "Road", s => RoadOp.Draw(world, Road, s)));
        var roads = world.Roads;
        Assert.NotNull(roads);
        Assert.Single(commits);

        undo.Undo();
        Assert.Null(world.Roads);

        undo.Redo();
        Assert.Same(roads, world.Roads);
        Assert.Equal((byte)RoadType.Gravel, world.Roads![250, 200]);
    }

    [Fact]
    public void Undoing_a_new_biome_colour_takes_it_off_the_palette()
    {
        var world = WorldWithHouse();
        world.Biomes = LayerPaint.NewBiomeLayer(Size);
        var (runner, undo, _, _) = Runner();

        runner.Run(world, "Desert", s => LayerPaint.PaintBiome(world, 256, 256, new BrushTip(40), 0xFFE477, s));
        Assert.Equal([LayerPaint.DefaultBiome, 0xFFE477u], world.Biomes.Palette);

        undo.Undo();
        Assert.Equal([LayerPaint.DefaultBiome], world.Biomes.Palette);
        Assert.All(world.Biomes.Indices.Data, i => Assert.Equal(0, i));

        undo.Redo();
        Assert.Equal([LayerPaint.DefaultBiome, 0xFFE477u], world.Biomes.Palette);
        Assert.Equal(1, world.Biomes.Indices[256 / 8, 256 / 8]);
    }

    [Fact]
    public void An_edit_that_changes_nothing_is_not_an_undo_step()
    {
        var world = WorldWithHouse();
        var (runner, undo, failures, commits) = Runner();
        Assert.True(runner.Run(world, "Nothing", _ => { }));
        Assert.False(undo.CanUndo);
        Assert.Empty(commits);
        Assert.Empty(failures);
    }

    [Fact]
    public void Map_shows_the_right_biome_after_undoing_a_layer_and_painting_another_colour()
    {
        var world = WorldWithHouse();
        var (runner, undo, _, _) = Runner();
        var renderer = new MapRenderer(world, BiomeTable.Vanilla);
        var tile = new uint[MapRenderer.TileSize * MapRenderer.TileSize];

        runner.Run(world, "Desert", s => LayerPaint.PaintBiome(world, 256, 256, new BrushTip(40), 0xFFE477, s));
        renderer.RenderTile(1, 0, 0, MapLayers.Biomes, tile);
        uint desert = tile[128 + 128 * MapRenderer.TileSize];

        undo.Undo();
        Assert.Null(world.Biomes);
        runner.Run(world, "Snow", s => LayerPaint.PaintBiome(world, 256, 256, new BrushTip(40), 0xFFFFFF, s));
        renderer.RenderTile(1, 0, 0, MapLayers.Biomes, tile);

        Assert.NotEqual(desert, tile[128 + 128 * MapRenderer.TileSize]);
    }

    private static void Dab(EditRunner runner, World world, ushort value) =>
        runner.Run(world, "Dab", s =>
        {
            s.Touch(world.Height, new GridRect(0, 0, 10, 10));
            world.Height[0, 0] = value;
        });

    [Fact]
    public void Undo_back_to_the_save_point_is_not_a_change()
    {
        var world = WorldWithHouse();
        var (runner, undo, _, _) = Runner();
        Assert.True(undo.AtSavePoint);

        Dab(runner, world, 1);
        Dab(runner, world, 2);
        Assert.False(undo.AtSavePoint);

        undo.Undo();
        undo.Undo();
        Assert.True(undo.AtSavePoint);

        undo.Redo();
        Assert.False(undo.AtSavePoint);
    }

    [Fact]
    public void A_save_moves_the_save_point_and_a_new_edit_after_undo_leaves_it_behind()
    {
        var world = WorldWithHouse();
        var (runner, undo, _, _) = Runner();
        Dab(runner, world, 1);
        undo.MarkSaved(undo.Position);
        Assert.True(undo.AtSavePoint);

        // Undo past the save, then redo back to it.
        undo.Undo();
        Assert.False(undo.AtSavePoint);
        undo.Redo();
        Assert.True(undo.AtSavePoint);

        // Undo past the save and make a new edit: the saved step is gone from redo, so nothing gets back there.
        undo.Undo();
        Dab(runner, world, 3);
        Assert.False(undo.AtSavePoint);
        undo.Undo();
        Assert.False(undo.AtSavePoint);

        undo.Clear();
        Assert.True(undo.AtSavePoint);
    }

    [Fact]
    public void Dropping_old_steps_keeps_the_save_point_right()
    {
        var world = WorldWithHouse();
        // Room for about one step, so each new one drops the oldest.
        var undo = new UndoStack(maxBytes: 1);
        var runner = new EditRunner(undo);

        // Saved with nothing to undo; once the first step is dropped, undo can't get back there.
        Dab(runner, world, 1);
        Dab(runner, world, 2);
        undo.Undo();
        Assert.False(undo.AtSavePoint);

        // Saved after a step that is then dropped: the bottom of the history is now that save.
        undo.Clear();
        Dab(runner, world, 3);
        undo.MarkSaved(undo.Position);
        Dab(runner, world, 4);
        Assert.False(undo.AtSavePoint);
        undo.Undo();
        Assert.True(undo.AtSavePoint);
    }

    [Fact]
    public void AnExportPositionStillIdentifiesTheWorldAfterDroppingUndoSteps()
    {
        var world = WorldWithHouse();
        var undo = new UndoStack(maxBytes: 1);
        var runner = new EditRunner(undo);

        object original = undo.Position;
        Dab(runner, world, 1);
        object exported = undo.Position;
        Dab(runner, world, 2);
        undo.Undo();

        Assert.Same(exported, undo.Position);
        Assert.NotSame(original, undo.Position);
        undo.Redo();
        Assert.NotSame(exported, undo.Position);
    }

    [Fact]
    public void Large_feature_snapshots_drop_old_steps_but_keep_the_newest()
    {
        var world = TestWorlds.Flat(16);
        var features = new List<Feature>
        {
            new() { Clipped = Enumerable.Range(0, 200).Select(i => new[] { i % 16, i / 16, 10 }).ToList() }
        };
        var undo = new UndoStack(maxBytes: 9000);
        var runner = new EditRunner(undo);

        for (int x = 1; x <= 3; x++)
        {
            Assert.True(runner.Run(world, $"Move to {x}", s =>
            {
                s.TouchList(features, f => f.Clone(), GridRect.Empty);
                features[0].X = x;
            }));
        }

        Assert.True(undo.Bytes > 9000);
        Assert.Equal("Move to 3", undo.Undo()?.Name);
        Assert.Equal(2f, Assert.Single(features).X);
        Assert.Equal(200, features[0].Clipped.Count);
        Assert.False(undo.CanUndo);
    }

    private static List<int[]> Records(int count) => Enumerable.Range(0, count).Select(i => new[] { i, 0, 10 }).ToList();

    [Fact]
    public void Feature_edits_share_the_records_they_do_not_change()
    {
        const int Steps = 20;
        // At least 48 bytes for each water, height, spared and held record, and 40 for each cell.
        const long RecordBytes = 48 * 4000 + 40 * 100;
        var world = TestWorlds.Flat(16);
        var features = new List<Feature>
        {
            new()
            {
                Cells = Enumerable.Range(0, 100).Select(i => new[] { i, 0 }).ToList(),
                Water = Records(1000), Clipped = Records(1000), SparedGround = Records(1000), Held = Records(1000),
            }
        };
        // Room for the records of two steps if each had its own.
        var undo = new UndoStack(maxBytes: 2 * RecordBytes + 1000);
        var runner = new EditRunner(undo);

        long before = 0;
        for (int x = 1; x <= Steps; x++)
        {
            Assert.True(runner.Run(world, $"Move to {x}", s =>
            {
                s.TouchList(features, f => f.Clone(), GridRect.Empty);
                features[0].X = x;
            }));
            // The first step counts the records in full.
            if (x == 1) Assert.InRange(undo.Bytes, RecordBytes, RecordBytes + 1000);
            else Assert.InRange(undo.Bytes - before, 1, 1000);
            before = undo.Bytes;
        }

        for (int x = Steps; x >= 1; x--)
        {
            Assert.Equal($"Move to {x}", undo.Undo()?.Name);
            Assert.Equal(x - 1f, Assert.Single(features).X);
        }
        Assert.Equal(1000, features[0].Clipped.Count);
    }

    [Fact]
    public void Replaced_feature_records_count_with_the_old_ones()
    {
        const long OldBytes = 48 * 1000, NewBytes = 48 * 3000;
        var world = TestWorlds.Flat(16);
        var features = new List<Feature> { new() { Clipped = Records(1000) } };
        var undo = new UndoStack();
        var runner = new EditRunner(undo);
        void Edit(Action change) => Assert.True(runner.Run(world, "Edit", s =>
        {
            s.TouchList(features, f => f.Clone(), GridRect.Empty);
            change();
        }));

        Edit(() => features[0].Clipped = Records(3000));
        long one = undo.Bytes;
        Assert.InRange(one, OldBytes, OldBytes + 1000);
        Edit(() => features[0].X = 1);
        long two = undo.Bytes;
        Assert.InRange(two, OldBytes + NewBytes, OldBytes + NewBytes + 1000);
        Edit(() => features[0].X = 2);
        long three = undo.Bytes;
        Assert.InRange(three, two + 1, two + 1000);

        undo.Undo();
        undo.Undo();
        Assert.Equal(3000, features[0].Clipped.Count);
        Assert.InRange(undo.Bytes, OldBytes + NewBytes, three);
        // The old records are only in the live list now, and the new ones only in the redo steps.
        undo.Undo();
        Assert.Equal(1000, features[0].Clipped.Count);
        Assert.InRange(undo.Bytes, NewBytes, NewBytes + 1000);

        undo.Redo();
        undo.Redo();
        undo.Redo();
        Assert.Equal(3000, features[0].Clipped.Count);
        Assert.Equal(three, undo.Bytes);

        // A new edit drops the redo steps, and the records only they held.
        undo.Undo();
        undo.Undo();
        undo.Undo();
        Dab(runner, world, 1);
        Assert.InRange(undo.Bytes, 1, 1000);
        undo.Clear();
        Assert.Equal(0, undo.Bytes);
    }

    [Fact]
    public void Shared_road_ground_counts_until_the_last_step_holding_it_is_dropped()
    {
        var world = TestWorlds.Flat(16);
        var ground = new byte[1024];
        var roads = new List<HighwayRoad> { new() { Ground = ground }, new() { Ground = ground } };
        var undo = new UndoStack(maxBytes: 1600);
        var runner = new EditRunner(undo);

        void EditRoads(string name, Action change) => Assert.True(runner.Run(world, name, s =>
        {
            s.TouchList(roads, r => r.Clone(), GridRect.Empty);
            change();
        }));

        EditRoads("First", () => roads[0].Radius = 1);
        long oneStep = undo.Bytes;
        Assert.InRange(oneStep, ground.Length + 1L, 1300L);
        EditRoads("Second", () => roads[0].Radius = 2);
        long twoSteps = undo.Bytes;
        Assert.Equal(2 * oneStep - ground.Length, twoSteps);
        EditRoads("Remove", roads.Clear);
        Assert.Equal(twoSteps, undo.Bytes);
        Assert.Equal("Remove", undo.Undo()?.Name);
        Assert.Equal("Second", undo.Undo()?.Name);
        Assert.False(undo.CanUndo);
        undo.Redo();
        undo.Redo();

        Dab(runner, world, 1);
        Assert.Equal(16 * 16 * sizeof(ushort), undo.Bytes);
        Assert.Equal("Dab", undo.Undo()?.Name);
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void The_first_road_layer_counts_only_while_held_for_redo()
    {
        var world = TestWorlds.Flat(16, water: true);
        var water = world.Water;
        var undo = new UndoStack(maxBytes: 128);
        var runner = new EditRunner(undo);
        var roads = new Grid<byte>(16, 16);

        Assert.True(runner.Run(world, "Add roads", _ => world.Roads = roads));
        long afterCommit = undo.Bytes;
        Assert.InRange(afterCommit, 1L, 128L);

        Assert.NotNull(undo.Undo());
        Assert.Null(world.Roads);
        Assert.Same(water, world.Water);
        Assert.Equal(afterCommit + roads.Data.Length, undo.Bytes);
        Assert.NotNull(undo.Redo());
        Assert.Same(roads, world.Roads);
        Assert.Same(water, world.Water);
        Assert.Equal(afterCommit, undo.Bytes);
    }

    [Fact]
    public void List_swaps_and_discarded_redo_keep_the_history_bytes_consistent()
    {
        var world = TestWorlds.Flat(16);
        var roads = new List<HighwayRoad>();
        var undo = new UndoStack();
        var runner = new EditRunner(undo);

        Dab(runner, world, 1);
        long heightBytes = undo.Bytes;
        Assert.True(runner.Run(world, "Add road record", s =>
        {
            s.TouchList(roads, r => r.Clone(), GridRect.Empty);
            roads.Add(new HighwayRoad { Ground = new byte[100] });
        }));
        long afterCommit = undo.Bytes;

        undo.Undo();
        Assert.Empty(roads);
        Assert.True(undo.Bytes > afterCommit + 100);
        undo.Redo();
        Assert.Single(roads);
        Assert.Equal(afterCommit, undo.Bytes);
        undo.Undo();
        Dab(runner, world, 2);
        Assert.False(undo.CanRedo);
        Assert.Equal(2 * heightBytes, undo.Bytes);
        undo.Clear();
        Assert.Equal(0, undo.Bytes);
    }

    [Fact]
    public void Every_kind_of_saved_ground_counts_once_and_again_after_Clear()
    {
        var world = TestWorlds.Flat(16);
        var ground = new byte[4096];
        var pois = new List<WildernessPoi> { new() { Ground = ground, Road = new HighwayRoad { Ground = ground } } };
        var roadOnly = new List<WildernessPoi> { new() { Road = new HighwayRoad { Ground = ground } } };
        var bridges = new List<PlacedBridge> { new() { Grounds = [ground] } };
        world.Prefabs.Add(new PrefabInstance { Name = "a", Group = new PlacedPoiGroup(Guid.NewGuid(), "a", 0, ground) });
        var undo = new UndoStack();
        var runner = new EditRunner(undo);

        void Edit<T>(List<T> list, Func<T, T> clone) where T : class
        {
            Assert.True(runner.Run(world, "Edit", s => s.TouchList(list, clone, GridRect.Empty)));
            Assert.InRange(undo.Bytes, ground.Length, ground.Length + 2000);
        }

        // Clear must forget the shared ground too, or the next history would not count it.
        Edit(pois, p => p.Clone());
        undo.Clear();
        Edit(roadOnly, p => p.Clone());
        undo.Clear();
        Edit(bridges, b => b.Clone());
        undo.Clear();
        Edit(world.Prefabs, p => p.Clone());
        Edit(pois, p => p.Clone());
    }
}
