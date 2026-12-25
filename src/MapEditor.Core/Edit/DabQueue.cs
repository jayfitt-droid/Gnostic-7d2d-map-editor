namespace MapEditor.Core.Edit;

/// <summary>
/// The dabs of a brush stroke that are still to be made, in order. A large brush can take longer per dab than the mouse
/// needs to ask for the next, so they are made in slices that leave the window time for input and drawing. Each dab
/// carries its own settings, so a change of size or strength only reaches the dabs queued after it.
/// </summary>
/// <param name="make">Makes one dab.</param>
/// <param name="clock">The time now, from any fixed start.</param>
public sealed class DabQueue<T>(Action<T> make, Func<TimeSpan> clock)
{
    private readonly Queue<T> _dabs = new();

    public bool IsEmpty => _dabs.Count == 0;

    public void Add(T dab) => _dabs.Enqueue(dab);

    /// <summary>Drops the dabs that are left.</summary>
    public void Clear() => _dabs.Clear();

    /// <summary>
    /// Makes dabs until <paramref name="budget"/> has gone, but always at least one if there is any. If one fails, the
    /// rest are dropped before the error is passed on.
    /// </summary>
    public void MakeSlice(TimeSpan budget)
    {
        var start = clock();
        do
        {
            if (!MakeNext()) return;
        }
        while (clock() - start < budget);
    }

    /// <summary>Makes every dab that is left. If one fails, the rest are dropped before the error is passed on.</summary>
    public void MakeAll()
    {
        while (MakeNext()) { }
    }

    private bool MakeNext()
    {
        if (!_dabs.TryDequeue(out var dab)) return false;
        try
        {
            make(dab);
            return true;
        }
        catch
        {
            Clear();
            throw;
        }
    }
}
