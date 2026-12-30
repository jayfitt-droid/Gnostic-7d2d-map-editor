using System.Diagnostics;
using System.Windows;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;

namespace MapEditor.App;

internal enum GenerateAllResult
{
    Completed,
    Stopped,
    Cancelled,
}

public partial class MainWindow
{
    private sealed record GenerationBatch(IProgress<double>? Progress, CancellationToken Cancel)
    {
        /// <summary>What the stages so far left standing because of the Keep areas.</summary>
        public KeptItems Kept { get; set; } = KeptItems.None;
    }

    private async void GenerateAll_Click(object sender, RoutedEventArgs e) => await GenerateAllAsync();

    private async Task<GenerateAllResult> GenerateAllAsync()
    {
        if (_world is not { } world || RefuseWhileBusy() || _projectSettings.Generator is not { } gen)
            return GenerateAllResult.Stopped;
        await _gameDataLoad;
        if (!CanResumeWorldWork(world)) return GenerateAllResult.Stopped;

        var g = _vm.Generate;
        g.RefreshFeatureRows(_vm.Mixer);
        var remaining = GeneratorPlan.Remaining(gen, _vm.Mixer);
        string label = g.GenerateAllLabel;
        if (remaining.Count == 0) return GenerateAllResult.Completed;
        if (!GenerateAllReady(world, gen, remaining[0])) return GenerateAllResult.Stopped;

        g.IsBatchRunning = true;
        try
        {
            return await RunBusyAsync(label, canCancel: true, async (progress, cancel, timer) =>
            {
                var batch = new GenerationBatch(progress, cancel);
                var finished = new HashSet<GeneratorStage>();
                while (true)
                {
                    // All stages done counts as done, even when Cancel came during a last stage that can't stop.
                    var next = GeneratorPlan.Remaining(gen, _vm.Mixer).Where(stage => !finished.Contains(stage)).ToList();
                    if (next.Count == 0)
                    {
                        _vm.Status = $"{label}: ran {finished.Count} stages in {timer.Elapsed.TotalSeconds:0.0} s.{GenerateSettingsText.Kept(batch.Kept)}";
                        return GenerateAllResult.Completed;
                    }

                    if (cancel.IsCancellationRequested)
                    {
                        _vm.Status = $"{label}: cancelled after {finished.Count} completed stages.";
                        return GenerateAllResult.Cancelled;
                    }

                    var stage = next[0];
                    string name = StageName(stage);
                    string previousStatus = _vm.Status;
                    if (CanResumeWorldWork(world, ownsBusyState: true))
                    {
                        g.Progress = 0;
                        previousStatus = _vm.Status = $"{label}: stage {finished.Count + 1} of {finished.Count + next.Count}, {name}...";
                        if (await RunBatchStageAsync(stage, gen, batch))
                        {
                            finished.Add(stage);
                            continue;
                        }
                    }

                    if (cancel.IsCancellationRequested)
                    {
                        _vm.Status = $"{label}: cancelled at {name} after {finished.Count} completed stages.";
                        return GenerateAllResult.Cancelled;
                    }

                    if (_vm.Status == previousStatus)
                        _vm.Status = $"{label}: stopped at {name} after {finished.Count} completed stages ({timer.Elapsed.TotalSeconds:0.0} s).";
                    return GenerateAllResult.Stopped;
                }
            });
        }
        finally
        {
            g.IsBatchRunning = false;
            g.RefreshDone();
        }
    }

    private bool GenerateAllReady(World world, GeneratorSettings gen, GeneratorStage first)
    {
        if (first == GeneratorStage.Terrain && !_vm.Generate.CanGenerateLandShape)
        {
            _vm.Status = "Click Edit land to draw the land first.";
            return false;
        }
        if (first == GeneratorStage.Terrain && world.Biomes is null)
        {
            _vm.Status = "This world has no biome map, which the terrain follows. Paint biomes first.";
            return false;
        }
        if (!GenerationGameDataReady("Generate All")) return false;

        // Earlier stages can invalidate later stages that already have a mark.
        var possible = GeneratorRunner.Order.Where(stage => stage >= first && !GeneratorPlan.IsOff(gen, _vm.Mixer, stage));
        foreach (var stage in possible)
        {
            bool ready = stage switch
            {
                GeneratorStage.Terrain => TerrainStampsReady(),
                GeneratorStage.TownSites => TownsReady(),
                GeneratorStage.Features => FeaturesReady(),
                GeneratorStage.Wilderness => WildernessReady(),
                _ => true,
            };
            if (!ready) return false;
        }
        return true;
    }

    private bool GenerationGameDataReady(string title)
    {
        if (_install is not null && _vm.Mixer != RwgMixer.Empty && _vm.Prefabs.Count != 0) return true;
        ThemedMessageBox.Show(this, new("Set the game folder first", "The editor needs it to load the game's generation data.")
            {
                Body = "Set the game folder under Edit > Game Folder.",
            },
            title, MessageBoxButton.OK, MessageBoxImage.Information);
        return false;
    }

    private Task<bool> RunBatchStageAsync(GeneratorStage stage, GeneratorSettings gen, GenerationBatch batch) => stage switch
    {
        GeneratorStage.Terrain => GenerateTerrainAsync(drawing: null, batch),
        GeneratorStage.TownSites => PlanAndBuildTownsAsync(gen, batch),
        GeneratorStage.Features => GenerateFeaturesAsync(batch),
        GeneratorStage.Highways => GenerateHighwaysAsync(batch),
        GeneratorStage.Wilderness => GenerateWildernessAsync(batch),
        GeneratorStage.Spawns => GenerateSpawnsAsync(batch),
        _ => throw new ArgumentOutOfRangeException(nameof(stage)),
    };

    private async Task<bool> PlanAndBuildTownsAsync(GeneratorSettings gen, GenerationBatch batch)
    {
        if (!TownOutput.HasPlanned(gen) && !await PlanTownSitesAsync(batch: batch)) return false;
        if (!TownOutput.HasPlanned(gen)) return true;
        return !batch.Cancel.IsCancellationRequested && await BuildTownsAsync(batch);
    }
}
