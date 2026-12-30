using MapEditor.Core.Edit;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Generate;

/// <summary>The generator settings that a stage edit can change outside its world and placed lists.</summary>
public static class GeneratorEditState
{
    /// <summary>
    /// Saves the settings in the undo step. Set <paramref name="trackCompletion"/> when a change to completion
    /// marks alone should create an undo step.
    /// </summary>
    public static void Touch(EditSession session, GeneratorSettings settings, bool trackCompletion = false) =>
        Touch(session, settings, trackCompletion, null);

    /// <summary>
    /// Replaces the Keep areas. The undo step holds nothing else, so undoing it leaves seeds and marks that changed since alone.
    /// </summary>
    public static void SetKeepAreas(EditSession session, GeneratorSettings settings, IReadOnlyList<KeepArea> areas)
    {
        session.TouchState((settings, nameof(GeneratorSettings.KeepAreas)), () => settings.KeepAreas,
            value => settings.KeepAreas = (IReadOnlyList<KeepArea>)value!, ReferenceEquals);
        settings.KeepAreas = areas;
    }

    /// <summary>
    /// Records the generator state and applies the seeds before the stage runs. For Coast, the returned action
    /// records the final biome choice if the caller adjusts it again before commit.
    /// </summary>
    public static Action? Reroll(EditSession session, GeneratorSettings settings, GeneratorSeeds seeds)
    {
        var shape = settings.Terrain.Shape;
        bool coastChanged = seeds.Coast != shape.Seed && shape.Kind is not (LandShapeKind.Edges or LandShapeKind.Drawn);
        var coast = coastChanged ? new CoastBiomeEdit(settings) : null;
        Touch(session, settings, trackCompletion: false, coast);
        seeds.ApplyTo(settings);
        if (coast is null) return null;
        settings.FitBiomesToChangedLand();
        coast.RecordChoice(settings);
        return () => coast.RecordChoice(settings);
    }

    private static void Touch(EditSession session, GeneratorSettings settings, bool trackCompletion, CoastBiomeEdit? coast)
    {
        session.TouchState(settings, () => new State([.. settings.Done], [.. settings.RanEmpty],
            (TerrainType[]?)settings.TerrainPlan?.Clone(), settings.GeneratedLand?.Clone(), settings.Biomes,
            settings.Biomes?.PlannedFor.Clone(), settings.RoadPlan, settings.BiomeMask, [.. settings.GroupSites], settings.KeepAreas, GeneratorSeeds.Of(settings)), value =>
        {
            var state = (State)value!;
            settings.Done = [.. state.Done];
            settings.RanEmpty = [.. state.RanEmpty];
            settings.TerrainPlan = (TerrainType[]?)state.Plan?.Clone();
            settings.BiomeMask = state.BiomeMask;
            settings.GeneratedLand = state.GeneratedLand?.Clone();
            settings.RoadPlan = state.RoadPlan;
            settings.GroupSites = [.. state.GroupSites];
            settings.KeepAreas = state.KeepAreas;
            // Keep the same layout object so later share edits survive. A layout made after a step that had none
            // also stays, so All biomes always has one.
            bool keepNewLayout = coast?.SwapChoice(settings) == false;
            var seeds = state.Seeds;
            if (keepNewLayout) seeds = seeds with { Biomes = null };
            else
            {
                settings.Biomes = state.Biomes ?? settings.Biomes;
                if (state.Biomes is { } biomes && state.PlannedFor is { } planned) biomes.PlannedFor = planned.Clone();
            }
            seeds.ApplyTo(settings);
        }, (a, b) =>
        {
            var old = (State)a!;
            var current = (State)b!;
            return old.Seeds == current.Seeds
                && (!trackCompletion || old.Done.SetEquals(current.Done) && old.RanEmpty.SetEquals(current.RanEmpty))
                && ReferenceEquals(old.RoadPlan, current.RoadPlan)
                && old.GroupSites.SequenceEqual(current.GroupSites)
                && ReferenceEquals(old.KeepAreas, current.KeepAreas)
                && ReferenceEquals(old.BiomeMask, current.BiomeMask)
                && ReferenceEquals(old.Biomes, current.Biomes)
                && (old.GeneratedLand is { } land ? land.SameLand(current.GeneratedLand) : current.GeneratedLand is null)
                && (old.PlannedFor is { } planned ? planned.SameLand(current.PlannedFor) : current.PlannedFor is null);
        });
    }

    private sealed record State(HashSet<GeneratorStage> Done, HashSet<GeneratorStage> RanEmpty, TerrainType[]? Plan,
        LandShape? GeneratedLand, BiomeLayoutSettings? Biomes, LandShape? PlannedFor, RoadPlan? RoadPlan,
        BiomeMaskRecord? BiomeMask, GroupSite[] GroupSites, IReadOnlyList<KeepArea> KeepAreas, GeneratorSeeds Seeds);

    private sealed record BiomeChoice(TerrainBiomeMode Mode, BiomeLayoutSettings? Biomes, BiomeLayoutKind? Layout)
    {
        public static BiomeChoice Of(GeneratorSettings settings) => new(settings.BiomeMode, settings.Biomes, settings.Biomes?.Layout);
    }

    private sealed class CoastBiomeEdit(GeneratorSettings settings)
    {
        private BiomeChoice _stored = BiomeChoice.Of(settings);
        private BiomeChoice? _expected;

        public void RecordChoice(GeneratorSettings settings)
        {
            var choice = BiomeChoice.Of(settings);
            _expected = choice != _stored ? choice : null;
        }

        // Only swap a choice made by this Re-roll while it is still in use. A later choice stays on redo too.
        public bool SwapChoice(GeneratorSettings settings)
        {
            if (_expected is null) return ReferenceEquals(settings.Biomes, _stored.Biomes);
            var live = BiomeChoice.Of(settings);
            if (live != _expected)
            {
                _expected = null;
                return ReferenceEquals(live.Biomes, _stored.Biomes);
            }
            settings.BiomeMode = _stored.Mode;
            settings.Biomes = _stored.Biomes;
            if (_stored.Biomes is { } biomes && _stored.Layout is { } layout) biomes.Layout = layout;
            _expected = _stored;
            _stored = live;
            return true;
        }
    }
}
