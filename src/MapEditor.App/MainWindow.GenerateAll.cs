using System.Diagnostics;
using System.Windows;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;

namespace MapEditor.App;

public partial class MainWindow
{
    private sealed record GenerationBatch(IProgress<double>? Progress, CancellationToken Cancel);

    private async void GenerateAll_Click(object sender, RoutedEventArgs e) => await GenerateAllAsync();

    private async Task GenerateAllAsync()
    {
        if (_world is not { } world || RefuseWhileBusy() || _projectSettings.Generator is not { } gen) return;
        await _gameDataLoad;
        if (!CanResumeWorldWork(world)) return;

        var g = _vm.Generate;
        g.RefreshFeatureRows(_vm.Mixer);
        var remaining = GeneratorPlan.Remaining(gen, _vm.Mixer);
        string label = g.GenerateAllLabel;
        if (remaining.Count == 0 || !GenerateAllReady(world, gen, remaining[0], label)) return;

        g.IsBatchRunning = true;
        try
        {
            await RunBusyAsync(label, canCancel: true, async (progress, cancel, timer) =>
            {
                var batch = new GenerationBatch(progress, cancel);
                var finished = new HashSet<GeneratorStage>();
                while (true)
                {
                    var next = GeneratorPlan.Remaining(gen, _vm.Mixer).Where(stage => !finished.Contains(stage)).ToList();
                    if (next.Count == 0)
                    {
                        _vm.Status = $"{label}: ran {finished.Count} stages in {timer.Elapsed.TotalSeconds:0.0} s.";
                        return true;
                    }

                    var stage = next[0];
                    string name = StageName(stage);
                    if (!cancel.IsCancellationRequested && CanResumeWorldWork(world, ownsBusyState: true))
                    {
                        g.Progress = 0;
                        _vm.Status = $"{label}: stage {finished.Count + 1} of {finished.Count + next.Count}, {name}...";
                        if (await RunBatchStageAsync(stage, gen, batch))
                        {
                            finished.Add(stage);
                            continue;
                        }
                    }

                    _vm.Status = $"{label}: stopped at {name} after {finished.Count} completed stages ({timer.Elapsed.TotalSeconds:0.0} s).";
                    return false;
                }
            });
        }
        finally
        {
            g.IsBatchRunning = false;
            g.RefreshDone();
        }
    }

    private bool GenerateAllReady(World world, GeneratorSettings gen, GeneratorStage first, string label)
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
        if (_install is null || _vm.Mixer == RwgMixer.Empty || _vm.Prefabs.Count == 0)
        {
            ThemedMessageBox.Show(this, "Set the game folder under Settings > Game Folder so the editor can load the game's generation data.",
                label, MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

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
        if (!gen.Sites.Any(site => !site.Built) && !await PlanTownSitesAsync(batch: batch)) return false;
        if (!gen.Sites.Any(site => !site.Built)) return true;
        return !batch.Cancel.IsCancellationRequested && await BuildTownsAsync(batch);
    }
}
