using MapEditor.Core.Edit;
using MapEditor.Core.Model;

namespace MapEditor.Core.Outskirts;

/// <summary>
/// A copy of the ground and roads in some areas of a world and of its list of prefabs, to plan on in the background while
/// the world is shown and changed. Make it where the world may be read; <see cref="Open"/> works on any thread.
/// </summary>
internal sealed class GroundCopy
{
    private readonly World _source;
    private readonly PrefabInstance[] _prefabs;
    private readonly List<(GridRect Area, ushort[] Height, byte[]? Roads)> _areas = [];

    /// <param name="margin">How far past each area to copy, in metres.</param>
    public GroundCopy(World world, IEnumerable<GridRect> areas, int margin)
    {
        _source = world;
        _prefabs = [.. world.Prefabs];
        foreach (var r in areas)
        {
            var area = new GridRect(r.X0 - margin, r.Z0 - margin, r.X1 + margin, r.Z1 + margin).Clamp(world.Size, world.Size);
            _areas.Add((area, Cut(world.Height, area), world.Roads is { } roads ? Cut(roads, area) : null));
        }
    }

    /// <summary>
    /// A world with the copied ground, and none elsewhere, to change freely. Its water, biomes and radiation are the
    /// source's own: read them only.
    /// </summary>
    public World Open()
    {
        var world = new World
        {
            Name = _source.Name, Size = _source.Size, Height = new Grid<ushort>(_source.Size, _source.Size),
            Roads = _areas.Any(a => a.Roads is not null) ? new Grid<byte>(_source.Size, _source.Size) : null,
            Biomes = _source.Biomes, Water = _source.Water, Radiation = _source.Radiation,
        };
        foreach (var (area, height, roads) in _areas)
        {
            Paste(height, world.Height, area);
            if (roads is not null) Paste(roads, world.Roads!, area);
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
