using MapEditor.Core.Edit;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Generate;

/// <summary>The generator settings that a stage edit can change outside its world and placed lists.</summary>
public static class GeneratorEditState
{
    /// <summary>
    /// Saves the settings in the undo step. A caller that changes a seed as part of the edit can call this before
    /// changing it, or supply the seeds from before the edit was started. Set <paramref name="trackCompletion"/>
    /// when a change to completion marks alone should create an undo step.
    /// </summary>
    public static void Touch(EditSession session, GeneratorSettings settings, int[]? seedsBefore = null, bool trackCompletion = false)
    {
        var before = seedsBefore;
        session.TouchState(settings, () =>
        {
            var state = new State([.. settings.Done], [.. settings.RanEmpty], (TerrainType[]?)settings.TerrainPlan?.Clone(),
                settings.GeneratedLand?.Clone(), settings.Biomes, settings.Biomes?.PlannedFor.Clone(), settings.RoadPlan,
                settings.BiomeMask, before ?? SeedsOf(settings));
            before = null;
            return state;
        }, value =>
        {
            var state = (State)value!;
            settings.Done = [.. state.Done];
            settings.RanEmpty = [.. state.RanEmpty];
            settings.TerrainPlan = (TerrainType[]?)state.Plan?.Clone();
            settings.BiomeMask = state.BiomeMask;
            settings.GeneratedLand = state.GeneratedLand?.Clone();
            settings.RoadPlan = state.RoadPlan;
            // The same layout object, so pattern and share changes made since the edit survive its undo. The Biomes
            // choice is a setting no edit changes, so undo leaves it alone; a layout made for it since the edit stays
            // too, so All biomes always has one.
            settings.Biomes = state.Biomes ?? settings.Biomes;
            var seeds = state.Seeds;
            (settings.WorldSeed, settings.Terrain.Seed, settings.Terrain.Shape.Seed, settings.Towns.Seed,
                settings.Features.Seed, settings.Highways.Seed, settings.Wilderness.Seed, settings.Spawns.Seed) =
                (seeds[0], seeds[1], seeds[2], seeds[3], seeds[4], seeds[5], seeds[6], seeds[7]);
            settings.Terrain.Erosion = settings.Terrain.Erosion with { Seed = seeds[9] };
            // A step taken with no layout holds no biome seed (0), so a layout made since keeps its own (#596).
            if (state.Biomes is { } biomes)
            {
                if (state.PlannedFor is not null) biomes.PlannedFor = state.PlannedFor.Clone();
                biomes.Seed = seeds[8];
            }
        }, (a, b) =>
        {
            var old = (State)a!;
            var current = (State)b!;
            return old.Seeds[8] == current.Seeds[8] && old.Seeds[9] == current.Seeds[9]
                && (!trackCompletion || old.Done.SetEquals(current.Done) && old.RanEmpty.SetEquals(current.RanEmpty))
                && ReferenceEquals(old.RoadPlan, current.RoadPlan)
                && ReferenceEquals(old.BiomeMask, current.BiomeMask)
                && ReferenceEquals(old.Biomes, current.Biomes)
                && (old.GeneratedLand is { } land ? land.SameLand(current.GeneratedLand) : current.GeneratedLand is null)
                && (old.PlannedFor is { } planned ? planned.SameLand(current.PlannedFor) : current.PlannedFor is null);
        });
    }

    /// <summary>Captures the seeds before a Re-roll changes one.</summary>
    public static int[] SeedsOf(GeneratorSettings settings) =>
        [settings.WorldSeed, settings.Terrain.Seed, settings.Terrain.Shape.Seed, settings.Towns.Seed, settings.Features.Seed,
            settings.Highways.Seed, settings.Wilderness.Seed, settings.Spawns.Seed, settings.Biomes?.Seed ?? 0,
            settings.Terrain.Erosion.Seed];

    private sealed record State(HashSet<GeneratorStage> Done, HashSet<GeneratorStage> RanEmpty, TerrainType[]? Plan,
        LandShape? GeneratedLand, BiomeLayoutSettings? Biomes, LandShape? PlannedFor, RoadPlan? RoadPlan,
        BiomeMaskRecord? BiomeMask, int[] Seeds);
}
