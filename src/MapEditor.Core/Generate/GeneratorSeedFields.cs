using System.ComponentModel;

namespace MapEditor.Core.Generate;

/// <summary>The Generate panel's seed fields, which refresh together when any seed changes.</summary>
public sealed class GeneratorSeedFields(Func<GeneratorSettings> settings, Action<bool> edited) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public int World
    {
        get => settings().WorldSeed;
        set => Set(World, value, s => s.SetWorldSeed(value), changesShape: true);
    }

    public int Terrain
    {
        get => settings().Terrain.Seed;
        set => Set(Terrain, value, s => s.Terrain.Seed = value);
    }

    public int Coast
    {
        get => settings().Terrain.Shape.Seed;
        set => Set(Coast, value, s => s.Terrain.Shape.Seed = value, changesShape: true);
    }

    public int Erosion
    {
        get => settings().Terrain.Erosion.Seed;
        set => Set(Erosion, value, s => s.Terrain.Erosion = s.Terrain.Erosion with { Seed = value });
    }

    public int Town
    {
        get => settings().Towns.Seed;
        set => Set(Town, value, s => s.Towns.Seed = value);
    }

    public int Feature
    {
        get => settings().Features.Seed;
        set => Set(Feature, value, s => s.Features.Seed = value);
    }

    public int Highway
    {
        get => settings().Highways.Seed;
        set => Set(Highway, value, s => s.Highways.Seed = value);
    }

    public int Wilderness
    {
        get => settings().Wilderness.Seed;
        set => Set(Wilderness, value, s => s.Wilderness.Seed = value);
    }

    public int Spawn
    {
        get => settings().Spawns.Seed;
        set => Set(Spawn, value, s => s.Spawns.Seed = value);
    }

    public int Biome
    {
        get => settings().Biomes?.Seed ?? World;
        set
        {
            if (settings().Biomes is { } layout) Set(layout.Seed, value, _ => layout.Seed = value);
        }
    }

    public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));

    private void Set(int previous, int value, Action<GeneratorSettings> apply, bool changesShape = false)
    {
        if (previous == value) return;
        apply(settings());
        edited(changesShape);
        Refresh();
    }
}
