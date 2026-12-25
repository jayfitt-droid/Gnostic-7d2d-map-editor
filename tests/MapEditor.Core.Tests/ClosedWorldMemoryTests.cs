using System.Runtime.CompilerServices;
using MapEditor.Core.Edit;
using MapEditor.Core.IO;
using MapEditor.Core.Model;

namespace MapEditor.Core.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ClosedWorldMemoryCollection
{
    public const string Name = "Closed world memory";
}

/// <summary>Runs alone: other test classes running at the same time would change how much memory is committed.</summary>
[Collection(ClosedWorldMemoryCollection.Name)]
public sealed class ClosedWorldMemoryTests
{
    private const long MiB = 1 << 20;

    [Fact]
    public void Release_gives_the_memory_of_dropped_arrays_back()
    {
        // Start without the memory other tests left behind, so only the arrays below count.
        ClosedWorldMemory.Release();
        long before = Committed();
        long held = CommitAndDropArrays();
        Assert.True(held - before > 450 * MiB, $"The arrays committed only {(held - before) / MiB} MiB.");

        ClosedWorldMemory.Release();

        long kept = Committed() - before;
        Assert.True(kept < 128 * MiB, $"{kept / MiB} MiB is still committed.");

        // Not inlined, so no local of this test keeps the arrays.
        [MethodImpl(MethodImplOptions.NoInlining)]
        static long CommitAndDropArrays()
        {
            // An ordinary collection keeps the memory of arrays this size, but gives back that of much larger ones.
            var arrays = new byte[128][];
            for (int i = 0; i < arrays.Length; i++) arrays[i] = new byte[4 * MiB];
            GC.Collect();
            long committed = Committed();
            GC.KeepAlive(arrays);
            return committed;
        }
    }

    [Fact]
    public async Task Release_tries_again_while_a_background_task_holds_the_world()
    {
        var holder = new object?[1];
        var closed = Hold(holder);
        int checks = 0;

        await ClosedWorldMemory.ReleaseAsync(closed, () =>
        {
            // The first release finds the world held; the task lets go of it before the second.
            if (++checks == 2) holder[0] = null;
            return false;
        }, TimeSpan.FromMilliseconds(1));

        Assert.Equal(2, checks);
        Assert.False(closed.IsAlive);

        // Not inlined, so no local of this test keeps the array.
        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference Hold(object?[] holder)
        {
            holder[0] = new byte[MiB];
            return new WeakReference(holder[0]);
        }
    }

    [Fact]
    public async Task Release_stops_when_another_world_is_open()
    {
        var held = new byte[1];
        int checks = 0;

        await ClosedWorldMemory.ReleaseAsync(new WeakReference(held), () => ++checks == 2, TimeSpan.FromMilliseconds(1));

        Assert.Equal(2, checks);
        GC.KeepAlive(held);
    }

    /// <summary>What the heap had committed at the end of the last collection.</summary>
    private static long Committed() => GC.GetGCMemoryInfo(GCKind.Any).TotalCommittedBytes;

    [Fact]
    public void Clearing_the_document_leaves_nothing_holding_the_world()
    {
        string dir = Directory.CreateTempSubdirectory("mapeditor-memory-").FullName;
        try
        {
            using var autosaves = new AutosaveStore(dir);
            var undo = new UndoStack();
            var document = new ProjectDocument(undo, autosaves);
            var world = OpenEditAndClear(document, undo);

            ClosedWorldMemory.Release();

            Assert.False(world.IsAlive);
            GC.KeepAlive(document);
            GC.KeepAlive(undo);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }

        // Not inlined, so no local of this test keeps the world.
        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference OpenEditAndClear(ProjectDocument document, UndoStack undo)
        {
            var world = TestWorlds.Flat(512);
            document.Replace(world, sourcePath: null);
            var edits = new EditRunner(undo);
            for (int i = 0; i < 3; i++)
            {
                ushort height = World.MetresToHeight(50 + i);
                Assert.True(edits.Run(world, "Raise", session =>
                {
                    session.Touch(world.Height, new GridRect(0, 0, 512, 512));
                    Array.Fill(world.Height.Data, height);
                    // A new layer makes the undo step refer to the world itself, not only to its grids.
                    world.Water ??= new Grid<byte>(512, 512);
                }));
            }
            undo.Undo();
            undo.Redo();
            undo.Undo();
            Assert.True(undo.CanUndo && undo.CanRedo);

            document.Clear();
            return new WeakReference(world);
        }
    }
}
