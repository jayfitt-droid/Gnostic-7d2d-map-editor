using MapEditor.Core.Model;

namespace MapEditor.Core.Outskirts;

/// <summary>
/// A set of layers as big as the map, all zero, for a <see cref="GroundCopy"/> to use. Each is made when it is first asked for.
/// </summary>
internal sealed class GroundLayers(int size)
{
    // To the cells, not to this set: a small object goes at any garbage collection, arrays this big only at a full one.
    private WeakReference<ushort[]>? _height;
    private WeakReference<byte[]>? _roads, _water;

    public int Size => size;

    public Grid<ushort> Height() => Layer(ref _height);
    public Grid<byte> Roads() => Layer(ref _roads);
    public Grid<byte> Water() => Layer(ref _water);

    private Grid<T> Layer<T>(ref WeakReference<T[]>? kept) where T : unmanaged
    {
        if (kept is null || !kept.TryGetTarget(out var cells)) kept = new(cells = new T[checked(size * size)]);
        return new(size, size, cells);
    }
}

/// <summary>
/// Keeps the layers of the last plan for the next one. On a 16k map a set takes about 1 GB, and .NET frees dropped ones late, so a
/// new set for each preview would pile up. A garbage collection can still free the set while nobody plans.
/// </summary>
internal sealed class GroundLayerPool
{
    /// <summary>The one that all previews share.</summary>
    public static GroundLayerPool Shared { get; } = new();

    private GroundLayers? _idle;

    /// <summary>The idle set, or a new one when that is in use or for another map size.</summary>
    public GroundLayers Take(int size) => Interlocked.Exchange(ref _idle, null) is { } idle && idle.Size == size ? idle : new(size);

    /// <summary>Gives back a set that nobody uses any more. Every cell must be zero again.</summary>
    public void Return(GroundLayers layers) => Interlocked.Exchange(ref _idle, layers);
}
