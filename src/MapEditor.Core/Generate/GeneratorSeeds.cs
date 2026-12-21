namespace MapEditor.Core.Generate;

/// <summary>A snapshot of the generator's seeds for an edit.</summary>
public sealed record GeneratorSeeds(int World, int Terrain, int Coast, int Erosion, int Towns, int Features,
    int Highways, int Wilderness, int Spawns, int? Biomes)
{
    public static GeneratorSeeds Of(GeneratorSettings settings) => new(settings.WorldSeed, settings.Terrain.Seed,
        settings.Terrain.Shape.Seed, settings.Terrain.Erosion.Seed, settings.Towns.Seed, settings.Features.Seed,
        settings.Highways.Seed, settings.Wilderness.Seed, settings.Spawns.Seed, settings.Biomes?.Seed);

    public void ApplyTo(GeneratorSettings settings)
    {
        settings.WorldSeed = World;
        settings.Terrain.Seed = Terrain;
        settings.Terrain.Shape.Seed = Coast;
        settings.Terrain.Erosion = settings.Terrain.Erosion with { Seed = Erosion };
        settings.Towns.Seed = Towns;
        settings.Features.Seed = Features;
        settings.Highways.Seed = Highways;
        settings.Wilderness.Seed = Wilderness;
        settings.Spawns.Seed = Spawns;
        // A step taken with no layout leaves the seed of a layout made since alone (#596).
        if (Biomes is { } seed && settings.Biomes is { } layout) layout.Seed = seed;
    }
}
