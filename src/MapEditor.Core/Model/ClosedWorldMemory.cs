namespace MapEditor.Core.Model;

/// <summary>Gives the memory of a closed world back to Windows.</summary>
public static class ClosedWorldMemory
{
    private const int Tries = 6;

    /// <summary>
    /// Gives the memory back off the calling thread. An autosave or another background task can still be using the world
    /// when it closes, so while <paramref name="closed"/> is alive this tries again a few times, after
    /// <paramref name="wait"/> and then after twice as long each time.
    /// </summary>
    /// <param name="closed">Refers to a part of the closed world.</param>
    /// <param name="worldOpen">Whether another world is open, which ends the work. Called on the calling context.</param>
    public static async Task ReleaseAsync(WeakReference closed, Func<bool> worldOpen, TimeSpan wait)
    {
        for (int i = 0; i < Tries && !worldOpen(); i++)
        {
            await Task.Run(Release);
            if (!closed.IsAlive) return;
            await Task.Delay(wait);
            wait *= 2;
        }
    }

    /// <summary>
    /// .NET otherwise keeps the memory of a closed world for later use, about 3 GB after edits on a 16k map, even after
    /// an ordinary full collection. The second collection takes what the finalizers let go of. Each one pauses every
    /// thread for a moment, so call this off the UI thread, once nothing refers to the world.
    /// </summary>
    public static void Release()
    {
        Collect();
        GC.WaitForPendingFinalizers();
        Collect();

        static void Collect() => GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }
}
