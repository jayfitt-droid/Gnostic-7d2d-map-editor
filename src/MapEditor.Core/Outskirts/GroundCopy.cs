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
    public GroundCopy(World world, IEnumerable<GridRect> areas, int margin)
    {
        (_name, _size) = (world.Name, world.Size);
        _biomes = world.Biomes is { } biomes ? new IndexedLayer(biomes.Indices.Clone(), [.. biomes.Palette]) : null;
        _radiation = world.Radiation?.Clone();
        _prefabs = [.. world.Prefabs];
        foreach (var r in areas)
        {
            var area = new GridRect(r.X0 - margin, r.Z0 - margin, r.X1 + margin, r.Z1 + margin).Clamp(world.Size, world.Size);
            _areas.Add((area, Cut(world.Height, area), world.Roads is { } roads ? Cut(roads, area) : null, world.Water is { } water ? Cut(water, area) : null));
        }
    }

    /// <summary>
    /// A world with the copied ground, and none elsewhere, to change freely. Its biomes and radiation are for each one it
    /// gives: read them only.
    /// </summary>
    public World Open(CancellationToken cancel = default)
    {
        cancel.ThrowIfCancellationRequested();
        var world = new World
        {
            Name = _name, Size = _size, Height = new Grid<ushort>(_size, _size),
            Roads = _areas.Any(a => a.Roads is not null) ? new Grid<byte>(_size, _size) : null,
            Water = _areas.Any(a => a.Water is not null) ? new Grid<byte>(_size, _size) : null,
            Biomes = _biomes, Radiation = _radiation,
        };
        foreach (var (area, height, roads, water) in _areas)
        {
            Paste(height, world.Height, area);
            if (roads is not null) Paste(roads, world.Roads!, area);
            if (water is not null) Paste(water, world.Water!, area);
        }
        world.Prefabs.AddRange(_prefabs);
        return world;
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
