using System.Diagnostics;
using System.Windows;
using MapEditor.App.Editing;
using MapEditor.Core.Generate;
using MapEditor.Core.Messages;
using MapEditor.Core.Model;

namespace MapEditor.App;

public partial class MainWindow
{
    // ---- town sites ----------------------------------------------------------

    /// <summary>Which 150 m cells can take a town; worked out again after every edit.</summary>
    private TownCells? _townCells;

    private TownCells TownCellsNow(World world)
    {
        bool cross = _projectSettings.Generator?.Towns.CrossBorders ?? false;
        // Ticking "Let towns cross biome borders" changes which cells are usable.
        if (_townCells is null || _townCellsCross != cross)
        {
            _townCells = TownCells.Build(world, _vm.Biomes, _vm.Prefabs, _projectSettings.Generator?.TerrainPlan, cross, _projectSettings.Tunnels);
            _townCellsCross = cross;
        }
        return _townCells;
    }

    private bool _townCellsCross;

    private bool TownsReady()
    {
        if (_vm.Mixer.Townships.Count == 0)
        {
            ThemedMessageBox.Show(this, new("Couldn't find the game's town data", "Town sites need the game's rwgmixer.xml and prefabs.")
                {
                    Body = "Set the game folder under Edit > Game Folder.",
                },
                "Town Sites", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }
        return true;
    }

    /// <summary>Plans the towns on every unbuilt site again (after an edit, undo, or a change to one of them) and shows them.</summary>
    private async Task ReplanTownsAsync(GenerationBatch? batch = null)
    {
        if (_world is not { } world || _projectSettings.Generator is not { } gen || (batch is null && _vm.IsBusy)) return;
        var g = _vm.Generate;
        if (gen.GroupSites.Count > 0 && !_groupRowsLoad.IsCompleted)
        {
            await _groupRowsLoad;
            if (!CanResumeWorldWork(world, ownsBusyState: batch is not null)) return;
        }
        var sites = gen.Sites.Where(s => !s.Built).ToList();
        if (sites.Count == 0)
        {
            g.ShowPlan([]);
            _genTools.Refresh();
            return;
        }
        bool ok = await RunBusyAsync(status: null, canCancel: false, async (_, cancel, _) =>
        {
            try
            {
                var stages = StagesFor(world, gen);
                var cells = TownCellsNow(world);
                var options = gen.Towns.Clone();
                g.ShowPlan(await Task.Run(() => stages.PlanTowns(cells, sites, options, cancel)));
                return true;
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                // The outlines were planned for the ground before the run; Build plans the towns again.
                g.HidePlan();
                _genTools.Refresh();
                return false;
            }
            catch (Exception ex)
            {
                // Often run without waiting for it, so a failure must be shown here or nobody sees it.
                App.LogError(ex);
                g.HidePlan();
                g.TownStatusShort = "Planning failed";
                _vm.Report($"Couldn't plan the towns: {ex.Message}. The world hasn't changed.", MessageKind.Error);
                _genTools.Refresh();
                return false;
            }
        }, batch);
        if (ok && batch is null) _ = _genTools.ShowPlanAsync(StagesFor(world, gen));
        else if (ok) _genTools.Refresh();
    }

    private async void TownsPlan_Click(object sender, RoutedEventArgs e) => await PlanTownSitesAsync();

    private async void TownsReroll_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.IsBusy) return;
        await PlanTownSitesAsync(newSeed: Random.Shared.Next(1, 1_000_000));
    }

    /// <summary>
    /// Picks and plans town sites. Plan towns asks before taking down built towns.
    /// Re-roll also asks when there is later output to take down.
    /// <paramref name="newSeed"/> is Re-roll's new town seed.
    /// </summary>
    private async Task<bool> PlanTownSitesAsync(int? newSeed = null, GenerationBatch? batch = null)
    {
        if (_world is not { } world || (batch is null && RefuseWhileBusy()) || _projectSettings.Generator is not { } gen) return false;
        await _gameDataLoad;
        await _groupRowsLoad;
        if (!CanResumeWorldWork(world, ownsBusyState: batch is not null)) return false;
        if (!TownsReady()) return false;
        if (newSeed is null ? TownOutput.HasBuilt(gen, world) : GeneratorStages.TownRerollNeedsTakeDown(gen, world))
        {
            return await TakeDownAndReplanAsync(world, gen, newSeed, batch);
        }
        var g = _vm.Generate;
        var options = gen.Towns.Clone();
        if (newSeed is { } seed) options.Seed = seed;
        var keep = gen.Sites.Where(s => s.Built).ToList();
        var stages = StagesFor(world, gen);
        var outcome = await RunBusyAsync<(TownPlanResult Plan, Stopwatch Timer)?>("Planning the towns...", canCancel: false,
            async (_, cancel, sw) =>
            {
                try
                {
                    var cells = TownCellsNow(world);
                    var plan = await Task.Run(() => stages.PlanTownSites(cells, options, keep, cancel));
                    return (plan, sw);
                }
                catch (OperationCanceledException) when (cancel.IsCancellationRequested)
                {
                    return null;
                }
                catch (Exception ex)
                {
                    App.LogError(ex);
                    // Setting the full text clears the short line, so the short line comes second.
                    g.TownStatus = $"Planning failed: {ex.Message}";
                    g.TownStatusShort = "Planning failed";
                    _vm.Report($"Couldn't plan the towns: {ex.Message}. The world and the sites list haven't changed.", MessageKind.Error);
                    return null;
                }
            }, batch);
        if (outcome is not { } plannedRun || batch?.Cancel.IsCancellationRequested == true
            || !CanResumeWorldWork(world, ownsBusyState: batch is not null)) return false;
        var (plan, sw) = plannedRun;
        var (result, towns) = plan;
        if (!_edits.Run(world, newSeed is null ? "Plan towns" : "Re-roll towns", session =>
        {
            NoteGeneratorState(session, $"seed {options.Seed}");
            stages.ApplyTownPlan(session, result, options.Seed);
        }))
            return false;
        g.ShowPlan(towns);
        g.Refresh();
        string planned = GenerateSettingsText.TownsAndGroups(towns.Count, result.GroupSites.Count);
        SetStageStatus(GeneratorStage.TownSites,
            $"Planned {planned} with seed {options.Seed} in {sw.Elapsed.TotalSeconds:0.0} s." + PlanNotes(result),
            $"Planned {planned}, not built yet" + (HasPlanNotes(result) ? "; some didn't fit" : ""));
        ShowRunStatus("Towns planned. Check them on the map, then Build. Nothing has changed in the world yet.");
        // In a run of all stages the towns are built next.
        if (batch is null) _ = _genTools.ShowPlanAsync(stages);
        else _genTools.Refresh();
        return true;
    }

    private static bool HasPlanNotes(TownSiteResult result) => result.Shortfalls.Count + result.GroupNotes.Count > 0;

    private static string PlanNotes(TownSiteResult result) =>
        (result.Shortfalls.Count > 0 ? " No room for all of: " + string.Join("; ", result.Shortfalls) + "." : "")
        + string.Concat(result.GroupNotes.Select(note => " " + note));

    /// <summary>Asks before taking down generated output and planning new town sites in one undo step.</summary>
    private async Task<bool> TakeDownAndReplanAsync(World world, GeneratorSettings gen, int? newSeed, GenerationBatch? batch)
    {
        var (townsDown, groupsDown, othersDown) = StagesFor(world, gen).TownsToTakeDown();
        var question = GenerateSettingsText.ReplanTownsQuestion(townsDown, groupsDown, reroll: newSeed is not null,
            tunnels: GeneratorStages.TunnelsOnRoads(gen, _projectSettings.Tunnels, world) > 0, keepAreas: gen.KeepAreas.Count > 0);
        // With Keep areas, all that stands can be what stays, for example after new terrain.
        if ((townsDown + groupsDown > 0 || othersDown || gen.KeepAreas.Count == 0)
            && ThemedMessageBox.Show(this, question, "Town Sites", MessageBoxButton.OKCancel, MessageBoxImage.Question,
                [newSeed is null ? "Plan towns" : "Re-roll towns", "Cancel"]) != MessageBoxResult.OK)
            return false;

        var g = _vm.Generate;
        var library = _vm.Prefabs;
        var stages = StagesFor(world, gen);
        int townSeed = gen.Towns.Seed;
        var outcome = await RunStageAsync(world, newSeed is null ? "Plan towns again" : "Re-roll towns",
            "Taking down generated output and planning new towns...", canCancel: false,
            (session, _, cancel) => stages.ReplanTowns(session, cancel), session =>
            {
                var seeds = newSeed is { } seed ? GeneratorSeeds.Of(gen) with { Towns = seed } : null;
                townSeed = seeds?.Towns ?? gen.Towns.Seed;
                NoteGeneratorState(session, $"seed {townSeed}", seeds);
            }, batch);
        _townCells = null;
        if (outcome is null)
        {
            TownSiteStage.MarkBuilt(world, library, gen.Sites);
            return false;
        }
        var (run, ran, sw) = outcome;
        var (result, towns) = run.Result;
        int takenDown = run.Changes.Towns;
        int featuresOut = run.Changes.Features;
        g.ShowPlan(towns);
        g.RefreshFeatures();
        NoteHighwaysTakenDown(run.Changes);
        if (featuresOut > 0)
            SetStageStatus(GeneratorStage.Features, $"{featuresOut} feature stamp{(featuresOut == 1 ? " was" : "s were")} taken out for the new town plan; Generate presses them in again.");
        Map.InvalidateRegion(ran.Bounds);
        Map.InvalidateVisual();
        _prefabTools.Refresh();
        _townTools.Refresh();
        if (batch is null) _ = _genTools.ShowPlanAsync(stages);
        else _genTools.Refresh();
        string planned = GenerateSettingsText.TownsAndGroups(towns.Count, result.GroupSites.Count);
        string planStatus = takenDown + run.Changes.Groups > 0
            ? $"Took {GenerateSettingsText.TownsAndGroups(takenDown, run.Changes.Groups, "built")} down and planned "
              + GenerateSettingsText.TownsAndGroups(towns.Count, result.GroupSites.Count, "new")
            : $"Planned {planned}";
        SetStageStatus(GeneratorStage.TownSites,
            $"{planStatus} with seed {townSeed} in {sw.Elapsed.TotalSeconds:0.0} s." + PlanNotes(result),
            $"Planned {planned}, not built yet" + (HasPlanNotes(result) ? "; some didn't fit" : ""), run.Changes.Kept,
            GenerateSettingsText.FeaturesAtTunnels(run.Changes));
        g.RefreshDone();
        ShowRunStatus("Towns planned. Check them on the map, then Build. Undo (Ctrl+Z) puts everything back." + BridgeNote(run.Changes));
        return true;
    }

    private void TownsDefaults_Click(object sender, RoutedEventArgs e)
    {
        if (_projectSettings.Generator is not { } gen) return;
        gen.Towns.Rows = TownSiteStage.DefaultRows(_vm.Mixer);
        _vm.Generate.RefreshTownRows();
        // The table no longer comes from a preset.
        _vm.Generate.SelectedTownPreset = null;
        MarkSettingsChanged();
    }

    private void TownsClear_Click(object sender, RoutedEventArgs e)
    {
        if (_world is not { } world || _projectSettings.Generator is not { } gen || _vm.IsBusy) return;
        if (TownOutput.HasPlanned(gen))
        {
            var stages = StagesFor(world, gen);
            if (!_edits.Run(world, "Clear town plan", session =>
            {
                NoteGeneratorState(session);
                stages.ClearTownPlan(session);
            })) return;
        }
        _vm.Generate.HidePlan();
        SetStageStatus(GeneratorStage.TownSites, "Plan cleared.");
        ShowRunStatus("Town plan cleared. Undo (Ctrl+Z) brings it back.");
        _genTools.Refresh();
    }

    private async void TownsBuild_Click(object sender, RoutedEventArgs e) => await BuildTownsAsync();

    /// <summary>Builds every planned town as one undo step, planned afresh so it fits the world as it is now.</summary>
    private async Task<bool> BuildTownsAsync(GenerationBatch? batch = null)
    {
        if (_world is not { } world || (batch is null && RefuseWhileBusy()) || _projectSettings.Generator is not { } gen) return false;
        if (batch is not null && !CanResumeWorldWork(world, ownsBusyState: true)) return false;
        if (!TownOutput.HasPlanned(gen)) return false;
        if (gen.GroupSites.Count > 0 && !_groupRowsLoad.IsCompleted)
        {
            await _groupRowsLoad;
            if (!CanResumeWorldWork(world, ownsBusyState: batch is not null)) return false;
        }
        if (batch is null && !TownsReady()) return false;
        var g = _vm.Generate;
        var library = _vm.Prefabs;
        var stages = StagesFor(world, gen);
        var cells = TownCellsNow(world);
        _genTools.StopPlanningStreets();
        var outcome = await RunStageAsync(world, "Build towns", "Building the towns...", canCancel: false,
            (session, _, cancel) => stages.Towns(session, cells, cancel),
            session => NoteGeneratorState(session, $"seed {gen.Towns.Seed}"), batch);
        if (outcome is null)
        {
            TownSiteStage.MarkBuilt(world, library, gen.Sites);
            _ = _genTools.ShowPlanAsync(stages);
            return false;
        }
        var (run, ran, sw) = outcome;
        var (towns, featuresOut) = run.Result;
        g.HidePlan();
        Map.InvalidateRegion(ran.Bounds);
        Map.InvalidateVisual();
        _prefabTools.Refresh();
        _townTools.Refresh();
        _genTools.Refresh();
        int groups = run.Result.Groups;
        string builtText = groups == 0 ? $"{towns.Count} towns" : GenerateSettingsText.TownsAndGroups(towns.Count, groups);
        int pois = towns.Sum(t => t.Plan.PoiCount), traders = towns.Sum(t => t.Plan.TraderCount);
        var byName = towns.SelectMany(t => t.Plan.Prefabs).Where(p => library.Find(p.Name) is { IsTrader: true, IsPart: false })
            .GroupBy(p => p.Name.StartsWith("trader_", StringComparison.OrdinalIgnoreCase) ? p.Name[7..] : p.Name, StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase).Select(x => $"{x.Key} {x.Count()}").ToList();
        SetStageStatus(GeneratorStage.TownSites,
            $"Built {builtText}: {pois:N0} POIs and {traders} traders{(byName.Count > 0 ? $" ({string.Join(", ", byName)})" : "")}{GenerateSettingsText.Repeats(run.Result.Repeats)}, in {sw.Elapsed.TotalSeconds:0.0} s."
            + GenerateSettingsText.FeaturesInTheWay(featuresOut)
            + string.Concat(run.Result.TownNotes.Concat(run.Result.FeatureNotes).Concat(run.Result.GroupNotes).Select(note => " " + note)),
            $"Built {builtText}, {pois:N0} POIs, {traders} traders" + GenerateSettingsText.Repeats(run.Result.Repeats) + GenerateSettingsText.BuildNotesShort(run.Result), run.Changes.Kept,
            GenerateSettingsText.FeaturesAtTunnels(run.Changes));
        g.RefreshFeatures();
        NoteHighwaysTakenDown(run.Changes);
        ShowRunStatus($"Built {builtText} in {sw.Elapsed.TotalSeconds:0.0} s. Undo (Ctrl+Z) takes them all down again." + BridgeNote(run.Changes));
        _vm.SelectedTool = EditorTool.Select;
        // Generate all treats an empty town stage as complete.
        return batch is not null || towns.Count + groups > 0;
    }
}
