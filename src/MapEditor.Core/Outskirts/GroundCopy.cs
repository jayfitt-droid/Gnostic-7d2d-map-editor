using MapEditor.Core.Edit;
using MapEditor.Core.Model;

namespace MapEditor.Core.Outskirts;

/// <summary>
/// A copy of the ground, water and roads in some areas of a world, of its biomes and of its list of prefabs, to plan on in the
/// background while the world is shown and changed. Make it where the world may be read; <see cref="Open"/> works on any thread.
/// </summary>
internal sealed class GroundCopy
{
    private readonly string _name;
    private readonly int _size;
    private readonly PrefabInstance[] _prefabs;
    private readonly IndexedLayer? _biomes;
    private readonly Grid<byte>? _radiation;
    private readonly List<(GridRect Area, ushort[] Height, byte[]? Roads, byte[]? Water)> _areas = [];

    /// <param name="margin">How far past each area to copy, in metres.</param>
    /// <param name="fillsWater">
    /// Whether the planning can put water on dry ground, which it does only in a water layer that is there. Else dry areas get none.
    /// </param>
    public GroundCopy(World world, IEnumerable<GridRect> areas, int margin, bool fillsWater = false)
    {
        (_name, _size) = (world.Name, world.Size);
        _biomes = world.Biomes is { } biomes ? new IndexedLayer(biomes.Indices.Clone(), [.. biomes.Palette]) : null;
        _radiation = world.Radiation?.Clone();
        _prefabs = [.. world.Prefabs];
        foreach (var r in areas)
        {
            var area = new GridRect(r.X0 - margin, r.Z0 - margin, r.X1 + margin, r.Z1 + margin).Clamp(world.Size, world.Size);
            _areas.Add((area, Cut(world.Height, area), world.Roads is { } roads ? Cut(roads, area) : null,
                world.Water is { } water && (fillsWater || AnyIn(water, area)) ? Cut(water, area) : null));
        }
    }

    /// <summary>
    /// A world with the copied ground, and none elsewhere, on layers from <paramref name="pool"/>. Dispose of it when the
    /// planning ends, also when that fails.
    /// </summary>
    public Lease Open(GroundLayerPool pool, CancellationToken cancel = default)
    {
        cancel.ThrowIfCancellationRequested();
        var layers = pool.Take(_size);
        var world = new World
        {
            Name = _name, Size = _size, Height = layers.Height(),
            Roads = _areas.Any(a => a.Roads is not null) ? layers.Roads() : null,
            Water = _areas.Any(a => a.Water is not null) ? layers.Water() : null,
            Biomes = _biomes, Radiation = _radiation,
        };
        foreach (var (area, height, roads, water) in _areas)
        {
            Paste(height, world.Height, area);
            if (roads is not null) Paste(roads, world.Roads!, area);
            if (water is not null) Paste(water, world.Water!, area);
        }
        world.Prefabs.AddRange(_prefabs);
        return new Lease(this, world, layers, pool);
    }

    /// <summary>
    /// A world to plan on until it is disposed of. Change its ground only through <see cref="Session"/>, and keep no reference to
    /// the world or its layers: the next plan uses the same ones. Its biomes and radiation are for each one the copy gives:
    /// read them only.
    /// </summary>
    internal sealed class Lease(GroundCopy copy, World world, GroundLayers layers, GroundLayerPool pool) : IDisposable
    {
        private bool _ended;

        public World World => world;
        public EditSession Session { get; } = new("Plan outskirts", world);

        /// <summary>Clears what was copied and changed, not the whole layers: most of their memory was never touched.</summary>
        public void Dispose()
        {
            if (_ended) return;
            _ended = true;
            try
            {
                Session.Rollback();
                foreach (var (area, _, roads, water) in copy._areas)
                {
                    Clear(world.Height, area);
                    if (roads is not null) Clear(world.Roads!, area);
                    if (water is not null) Clear(world.Water!, area);
                }
            }
            catch (Exception)
            {
                // The plan itself is fine. The next one gets new layers.
                return;
            }
            pool.Return(layers);
        }
    }

    private static bool AnyIn(Grid<byte> grid, GridRect r)
    {
        for (int z = r.Z0; z < r.Z1; z++)
            if (grid.Row(z)[r.X0..r.X1].ContainsAnyExcept((byte)0)) return true;
        return false;
    }

    private static void Clear<T>(Grid<T> grid, GridRect r) where T : unmanaged
    {
        for (int z = r.Z0; z < r.Z1; z++) grid.Row(z)[r.X0..r.X1].Clear();
    }

    private static T[] Cut<T>(Grid<T> grid, GridRect r) where T : unmanaged
    {
        int width = r.X1 - r.X0;
        var cells = new T[width * (r.Z1 - r.Z0)];
        for (int z = r.Z0; z < r.Z1; z++) grid.Row(z).Slice(r.X0, width).CopyTo(cells.AsSpan((z - r.Z0) * width));
        return cells;
    }

    private static void Paste<T>(T[] cells, Grid<T> grid, GridRect r) where T : unmanaged
    {
        int width = r.X1 - r.X0;
        for (int z = r.Z0; z < r.Z1; z++) cells.AsSpan((z - r.Z0) * width, width).CopyTo(grid.Row(z)[r.X0..]);
    }
}
