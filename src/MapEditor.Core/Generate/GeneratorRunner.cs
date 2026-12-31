using System.Runtime.ExceptionServices;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Generate;

/// <summary>The game data the Generate stages read.</summary>
public sealed record GeneratorData(StampLibrary Stamps, RwgMixer Mixer, PrefabLibrary Prefabs, BiomeTable Biomes,
    IReadOnlyList<StoredPrefabInfo>? StoredPrefabs = null)
{
    /// <summary>The POI groups from installed mods, for the town sites stage.</summary>
    public IReadOnlyList<PoiGroup> Groups { get; init; } = [];
}

/// <summary>What one stage did, in a line, and how long it took.</summary>
public sealed record StageReport(GeneratorStage Stage, string Summary, TimeSpan Time)
{
    public StageChanges Changes { get; init; } = new();
}

/// <summary>
/// Runs Generate stages one after another with no one watching, as the Generate panel does when each button is
/// pressed in turn: terrain, town sites (planned and built), features, highways, wilderness, spawns. It keeps the same
/// bookkeeping in <see cref="GeneratorSettings"/> (the terrain plan, the sites, the placed lists and
/// <see cref="GeneratorSettings.Done"/>), so a project saved afterwards opens in the app ready to carry on.
/// </summary>
/// <remarks>
/// <see cref="Run"/> adds stages. Use <see cref="RunAgain"/> to run stages with the Generate panel's take-down rules.
/// </remarks>
public static class GeneratorRunner
{
    /// <summary>The stages in the order they run.</summary>
    public static IReadOnlyList<GeneratorStage> Order { get; } =
    [
        GeneratorStage.Terrain, GeneratorStage.TownSites, GeneratorStage.Features,
        GeneratorStage.Highways, GeneratorStage.Wilderness, GeneratorStage.Spawns,
    ];

    /// <summary>
    /// Runs <paramref name="stages"/> in <see cref="Order"/>, whatever order they are given in.
    /// <paramref name="progress"/> gets the running stage and how far through it is (0 to 1), and
    /// <paramref name="finished"/> gets each stage's report as soon as it is done.
    /// </summary>
    public static List<StageReport> Run(World world, GeneratorSettings settings, GeneratorData data, IEnumerable<GeneratorStage> stages,
        IProgress<(GeneratorStage Stage, double Done)>? progress = null, Action<StageReport>? finished = null,
        CancellationToken cancel = default)
    {
        var wanted = stages.ToHashSet();
        var run = Order.Where(wanted.Contains).ToList();
        if (run.Count == 0) return [];
        if (world.Biomes is null) throw new EditRefusedException("The world has no biome map, which the terrain follows. Paint biomes in the editor first.");
        var already = Order.SkipWhile(s => s != run[0]).Where(settings.Done.Contains).ToList();
        if (already.Count > 0)
            throw new EditRefusedException($"The {Name(already[0])} stage has already run on this world. Run stages only after the last one that ran.");

        ApplyRowDefaults(settings, data.Mixer);
        return RunStages(world, settings, new GeneratorStages(world, settings, data, addOnly: true), run,
            runAgain: false, seed: null, progress, finished, cancel);
    }

    /// <summary>
    /// Runs the named stages in order, taking down affected output and updating the tool bridges in place.
    /// Each stage runs in one edit. A seed override applies to a single stage.
    /// </summary>
    public static List<StageReport> RunAgain(World world, GeneratorSettings settings, GeneratorData data,
        List<PlacedBridge> bridges, IEnumerable<GeneratorStage> stages, int? seed = null,
        Action<StageReport>? finished = null, CancellationToken cancel = default, List<PlacedTunnel>? tunnels = null)
    {
        var wanted = stages.ToHashSet();
        var run = Order.Where(wanted.Contains).ToList();
        if (seed is not null && run.Count != 1)
            throw new ArgumentException("A seed override requires exactly one stage.", nameof(seed));
        if (run.Count == 0) return [];
        if (wanted.Contains(GeneratorStage.Terrain))
        {
            if (world.Biomes is null)
                throw new EditRefusedException("The world has no biome map, which the terrain follows. Paint biomes in the editor first.");
            var shape = settings.Terrain.Shape;
            if (shape.Kind == LandShapeKind.Drawn && shape.Drawing is null)
                throw new EditRefusedException("The land shape is set to Drawn, but the project has no land drawing. Draw the land in the editor first.");
        }
        ApplyRowDefaults(settings, data.Mixer);
        return RunStages(world, settings, new GeneratorStages(world, settings, data, bridges, bridgeWrecks: true, tunnels),
            run, runAgain: true, seed, progress: null, finished, cancel);
    }

    private static void ApplyRowDefaults(GeneratorSettings settings, RwgMixer mixer)
    {
        // Match the Generate panel: empty town rows take the game's numbers, and feature rows follow the mixer.
        if (settings.Towns.Rows.Count == 0) settings.Towns.Rows = TownSiteStage.DefaultRows(mixer);
        if (mixer.Townships.Count > 0 || settings.Features.Rows.Count > 0)
            settings.Features.Rows = FeatureStage.RowsFor(settings.Features, mixer);
    }

    private static List<StageReport> RunStages(World world, GeneratorSettings settings, GeneratorStages generator,
        List<GeneratorStage> stages, bool runAgain, int? seed, IProgress<(GeneratorStage Stage, double Done)>? progress,
        Action<StageReport>? finished, CancellationToken cancel)
    {
        var reports = new List<StageReport>();
        foreach (var stage in stages)
        {
            cancel.ThrowIfCancellationRequested();
            progress?.Report((stage, 0));
            var stageProgress = progress is null ? null : new StageProgress(stage, progress);
            var started = DateTime.UtcNow;
            var edits = new EditRunner(new UndoStack());
            edits.Failed += (_, failure) => ExceptionDispatchInfo.Throw(failure.Error);
            string summary = "";
            StageChanges changes = new();
            string Summarize<T>(StageRun<T> run, Func<StageRun<T>, string> summarize)
            {
                changes = run.Changes;
                string summary = summarize(run), features = GenerateSettingsText.FeaturesAtTunnels(run.Changes);
                return features.Length == 0 ? summary : summary + (summary.EndsWith('.') ? "" : ".") + features;
            }
            string RunHighways(EditSession session)
            {
                bool droppedPlan = runAgain && seed is not null && settings.RoadPlan is not null;
                var run = runAgain && seed is null
                    ? generator.Highways(session, stageProgress, cancel)
                    : generator.HighwaysIgnoringPlan(session, stageProgress, cancel);
                var result = droppedPlan
                    ? run.Result with { Notes = [.. run.Notes, "Dropped the saved road plan."] }
                    : run.Result;
                return Summarize(run, r => Highways(result, r.Seed));
            }
            edits.Run(world, Name(stage), session =>
            {
                if (seed is int value) SetSeed(settings, stage, value, session);
                summary = stage switch
                {
                    GeneratorStage.Terrain => Summarize(RunTerrain(generator, session, stageProgress, cancel),
                        run => Terrain(run.Result.Terrain, settings.Terrain.Seed)
                            + (run.Result.BiomeBands is { } bands ? $" {bands.Summary}" : "")),
                    GeneratorStage.TownSites => Summarize(RunTowns(generator, settings, world, session, runAgain, seed, cancel),
                        run => Towns(run, settings.Towns.Seed)),
                    GeneratorStage.Features => Summarize(generator.Features(session, stageProgress, cancel),
                        run => Features(run.Result, settings.Features.Seed)),
                    GeneratorStage.Highways => RunHighways(session),
                    GeneratorStage.Wilderness => Summarize(generator.Wilderness(session, stageProgress, cancel),
                        run => Wilderness(run.Result, settings.Wilderness)),
                    GeneratorStage.Spawns => Summarize(generator.Spawns(session, cancel),
                        run => Spawns(run.Result, settings.Spawns.Seed, world.Spawns.Count)),
                    _ => throw new ArgumentOutOfRangeException(nameof(stages), stage, null),
                };
            });
            progress?.Report((stage, 1));
            var report = new StageReport(stage, summary, DateTime.UtcNow - started) { Changes = changes };
            reports.Add(report);
            finished?.Invoke(report);
        }
        return reports;
    }

    private static void SetSeed(GeneratorSettings settings, GeneratorStage stage, int seed, EditSession session)
    {
        GeneratorEditState.Touch(session, settings);
        switch (stage)
        {
            case GeneratorStage.Terrain: settings.Terrain.Seed = seed; break;
            case GeneratorStage.TownSites: settings.Towns.Seed = seed; break;
            case GeneratorStage.Features: settings.Features.Seed = seed; break;
            case GeneratorStage.Highways: settings.Highways.Seed = seed; break;
            case GeneratorStage.Wilderness: settings.Wilderness.Seed = seed; break;
            case GeneratorStage.Spawns: settings.Spawns.Seed = seed; break;
        }
    }

    private static StageRun<TerrainRunResult> RunTerrain(GeneratorStages generator, EditSession session,
        IProgress<double>? progress, CancellationToken cancel)
    {
        var run = generator.Terrain(session, progress: progress, cancel: cancel);
        // Bridges on the ground being regenerated are removed without a rebuild attempt.
        return run with { Changes = run.Changes with { BridgesDropped = run.Changes.BridgesDropped + run.Result.Built.Bridges } };
    }

    private static StageRun<TownBuildResult> RunTowns(GeneratorStages generator, GeneratorSettings settings,
        World world, EditSession session, bool runAgain, int? seed, CancellationToken cancel)
    {
        if (!runAgain || (seed is null && TownOutput.HasPlanned(settings) && !TownOutput.HasBuilt(settings, world)))
            return generator.Towns(session, cancel: cancel);

        var plan = generator.ReplanTowns(session, cancel);
        // As Generate all does: no new site to build leaves the stage marked as run with nothing placed.
        if (!TownOutput.HasPlanned(settings))
            return new(new([], 0) { GroupNotes = plan.Result.SitePlan.GroupNotes }, plan.Changes, 0, plan.Notes);
        var build = generator.Towns(session, cancel: cancel);
        var changes = build.Changes with
        {
            Towns = plan.Changes.Towns + build.Changes.Towns,
            Groups = plan.Changes.Groups + build.Changes.Groups,
            Features = plan.Changes.Features + build.Changes.Features,
            Highways = plan.Changes.Highways + build.Changes.Highways,
            Wilderness = plan.Changes.Wilderness + build.Changes.Wilderness,
            Spawns = plan.Changes.Spawns + build.Changes.Spawns,
            Tunnels = plan.Changes.Tunnels + build.Changes.Tunnels,
            FeaturesStayed = Math.Max(plan.Changes.FeaturesStayed, build.Changes.FeaturesStayed),
            // Build tries the surviving bridges again. Count each bridge by its final outcome.
            BridgesDropped = plan.Changes.BridgesDropped + build.Changes.BridgesDropped,
        };
        return build with
        {
            Result = build.Result with { GroupNotes = [.. plan.Result.SitePlan.GroupNotes, .. build.Result.GroupNotes] },
            Changes = changes, Notes = [.. plan.Notes, .. build.Notes],
        };
    }

    /// <summary>A stage's name as the Generate panel shows it, in lower case.</summary>
    public static string Name(GeneratorStage stage) => stage switch
    {
        GeneratorStage.TownSites => "towns",
        _ => stage.ToString().ToLowerInvariant(),
    };

    private static string Terrain(TerrainResult result, int seed)
    {
        int Count(TerrainType t) => result.Plan.Count(p => p == t);
        return $"{result.Stamps:N0} stamps; {Count(TerrainType.Plains)} plains, {Count(TerrainType.Hills)} hills and "
               + $"{Count(TerrainType.Mountains)} mountain tiles (seed {seed})";
    }

    private static string Towns(StageRun<TownBuildResult> run, int seed)
    {
        var towns = run.Result.Towns;
        int pois = towns.Sum(t => t.Plan.PoiCount), traders = towns.Sum(t => t.Plan.TraderCount);
        int groups = run.Result.Groups;
        string[] siteNotes = [.. run.Result.TownNotes, .. run.Result.FeatureNotes, .. run.Result.GroupNotes];
        return $"{towns.Count} towns, {(groups > 0 ? GenerateSettingsText.PoiGroups(groups) + ", " : "")}{pois:N0} POIs, {traders} traders{GenerateSettingsText.Repeats(run.Result.Repeats)} (seed {seed})"
               + (run.Notes.Count > 0 ? ". No room for all of: " + string.Join("; ", run.Notes) : "")
               + (siteNotes.Length > 0 ? ". " + string.Join(" ", siteNotes) : "");
    }

    private static string Features(FeatureResult result, int seed)
    {
        var placed = StagePlacementCounts.Features(result.Added)
            .Select(f => $"{f.Count} {FeatureStage.Plural(f.Kind)}").ToList();
        return (placed.Count == 0 ? "nothing placed" : string.Join(", ", placed)) + $" (seed {seed})"
               + (result.Shortfalls.Count > 0 ? ". " + string.Join(" ", result.Shortfalls) : "");
    }

    internal static string Highways(HighwayResult result, int? seed)
    {
        var parts = new List<string>();
        foreach (var (kind, count) in StagePlacementCounts.Highways(result.Added))
        {
            var (one, many) = kind switch
            {
                HighwayKind.Highway => ("highway", "highways"),
                HighwayKind.Ring => ("ring road", "ring roads"),
                HighwayKind.Country => ("country road", "country roads"),
                HighwayKind.JoinUp => ("join-up road", "join-up roads"),
                HighwayKind.Bridge => ("bridge", "bridges"),
                _ => throw new ArgumentOutOfRangeException(nameof(kind)),
            };
            parts.Add($"{count} {(count == 1 ? one : many)}");
        }
        return (parts.Count == 0 ? "no roads" : string.Join(", ", parts) + $", {result.Kilometres:0} km") + $" (seed {seed})"
               + (result.Notes.Count > 0 ? ". " + string.Join(" ", result.Notes) : "");
    }

    private static string Wilderness(WildernessResult result, WildernessOptions options)
    {
        return $"{result.Added.Count} POIs, " + (options.Roads ? $"{result.Roads} gravel roads, {result.RoadKilometres:0} km" : "no roads")
               + $" (seed {options.Seed})" + (result.Notes.Count > 0 ? ". " + string.Join(" ", result.Notes) : "");
    }

    private static string Spawns(SpawnResult result, int seed, int total)
    {
        return $"{result.Added} spawns ({result.ByRoad} by gravel roads, {result.TopUp} topping up), {total} in all, "
               + $"{result.Traders} traders (seed {seed})" + (result.Notes.Count > 0 ? ". " + string.Join(" ", result.Notes) : "");
    }

    private sealed class StageProgress(GeneratorStage stage, IProgress<(GeneratorStage, double)> target) : IProgress<double>
    {
        public void Report(double value) => target.Report((stage, value));
    }
}
