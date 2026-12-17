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
            _townCells = TownCells.Build(world, _vm.Biomes, _vm.Prefabs, _projectSettings.Generator?.TerrainPlan, cross);
            _townCellsCross = cross;
        }
        return _townCells;
    }

    private bool _townCellsCross;

    private bool TownsReady()
    {
        if (_vm.Mixer.Townships.Count == 0)
        {
            ThemedMessageBox.Show(this, "Town sites need the game's rwgmixer.xml and prefabs. Set the game folder under Edit > Game Folder.",
                "Town sites", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }
        return true;
    }

    /// <summary>Plans the towns on every unbuilt site again (after an edit, undo, or a change to one of them) and shows them.</summary>
    private async Task ReplanTownsAsync(GenerationBatch? batch = null)
    {
        if (_world is not { } world || _projectSettings.Generator is not { } gen || (batch is null && _vm.IsBusy)) return;
        var g = _vm.Generate;
        var sites = gen.Sites.Where(s => !s.Built).ToList();
        if (sites.Count == 0)
        {
            g.Planned = [];
            _genTools.Refresh();
            return;
        }
        bool ok = await RunBusyAsync(status: null, canCancel: false, async (_, cancel, _) =>
        {
            try
            {
                var stages = StagesFor(world, gen);
                var cells = TownCellsNow(world);
                var traders = gen.Towns.Traders;
                g.Planned = await Task.Run(() => stages.PlanTowns(cells, sites, traders, cancel));
                return true;
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                // The outlines were planned for the ground before the run; Build plans the towns again.
                g.Planned = [];
                _genTools.Refresh();
                return false;
            }
            catch (Exception ex)
            {
                // Often run without waiting for it, so a failure must be shown here or nobody sees it.
                App.LogError(ex);
                g.Planned = [];
                g.TownStatusShort = "Planning failed";
                _vm.Report($"Couldn't plan the towns: {ex.Message}. The world hasn't changed.", MessageKind.Error);
                _genTools.Refresh();
                return false;
            }
        }, batch);
        if (ok) _genTools.Refresh();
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
        if (!CanResumeWorldWork(world, ownsBusyState: batch is not null)) return false;
        if (!TownsReady()) return false;
        if (newSeed is null ? gen.Sites.Any(s => s.Built) : GeneratorStages.TownRerollNeedsTakeDown(gen))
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
        g.Planned = towns;
        g.Refresh();
        int planned = towns.Count;
        SetStageStatus(GeneratorStage.TownSites,
            $"Planned {planned} town{(planned == 1 ? "" : "s")} with seed {options.Seed} in {sw.Elapsed.TotalSeconds:0.0} s."
            + (result.Shortfalls.Count > 0 ? " No room for all of: " + string.Join("; ", result.Shortfalls) + "." : ""),
            $"Planned {planned} town{(planned == 1 ? "" : "s")}, not built yet" + (result.Shortfalls.Count > 0 ? "; some didn't fit" : ""));
        ShowRunStatus("Towns planned. Check them on the map, then Build. Nothing has changed in the world yet.");
        _genTools.Refresh();
        return true;
    }

    /// <summary>Asks before taking down generated output and planning new town sites in one undo step.</summary>
    private async Task<bool> TakeDownAndReplanAsync(World world, GeneratorSettings gen, int? newSeed, GenerationBatch? batch)
    {
        int builtTowns = gen.Sites.Count(s => s.Built);
        string townsDown = builtTowns > 0 ? $"The editor will take down {builtTowns} built town{(builtTowns == 1 ? "" : "s")}. " : "";
        if (ThemedMessageBox.Show(this,
                townsDown + "The editor will remove generated lakes, rivers, canyons and craters. Features you placed by hand stay. "
                + "It will also remove any highways, wilderness POIs and spawns placed by Generate.\n\n"
                + $"{(newSeed is null ? "Plan the towns again?" : "Re-roll the towns?")} Undo (Ctrl+Z) puts everything back.",
                "Town sites", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return false;

        var g = _vm.Generate;
        var library = _vm.Prefabs;
        var stages = StagesFor(world, gen);
        int townSeed = gen.Towns.Seed;
        var outcome = await RunStageAsync(world, newSeed is null ? "Plan towns again" : "Re-roll towns",
            "Taking down generated output and planning new towns...", canCancel: false,
            (session, _, cancel) => stages.ReplanTowns(session, cancel), session =>
            {
                // The seed changes inside the edit, so undo puts the old one back with the towns.
                NoteGeneratorState(session);
                if (newSeed is { } seed) g.TownSeed = seed;
                townSeed = gen.Towns.Seed;
                session.HistoryDetail = $"seed {townSeed}";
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
        g.Planned = towns;
        g.RefreshFeatures();
        NoteHighwaysTakenDown(run.Changes);
        if (featuresOut > 0)
            SetStageStatus(GeneratorStage.Features, $"{featuresOut} feature stamp{(featuresOut == 1 ? " was" : "s were")} taken out for the new town plan; Generate presses them in again.");
        Map.InvalidateRegion(ran.Bounds);
        Map.InvalidateVisual();
        _prefabTools.Refresh();
        _townTools.Refresh();
        _genTools.Refresh();
        int planned = towns.Count;
        string planStatus = takenDown > 0
            ? $"Took {takenDown} built town{(takenDown == 1 ? "" : "s")} down and planned {planned} new"
            : $"Planned {planned}";
        SetStageStatus(GeneratorStage.TownSites,
            $"{planStatus} town{(planned == 1 ? "" : "s")} with seed {townSeed} in {sw.Elapsed.TotalSeconds:0.0} s."
            + (result.Shortfalls.Count > 0 ? " No room for all of: " + string.Join("; ", result.Shortfalls) + "." : ""),
            $"Planned {planned} town{(planned == 1 ? "" : "s")}, not built yet" + (result.Shortfalls.Count > 0 ? "; some didn't fit" : ""));
        g.RefreshDone();
        ShowRunStatus("Towns planned. Check them on the map, then Build. Undo (Ctrl+Z) puts everything back." + BridgeNote(run.Changes));
        return true;
    }

    private void TownsDefaults_Click(object sender, RoutedEventArgs e)
    {
        if (_projectSettings.Generator is not { } gen) return;
        gen.Towns.Rows = TownSiteStage.DefaultRows(_vm.Mixer);
        _vm.Generate.RefreshTownRows();
        MarkSettingsChanged();
    }

    private void TownsClear_Click(object sender, RoutedEventArgs e)
    {
        if (_world is not { } world || _projectSettings.Generator is not { } gen || _vm.IsBusy) return;
        if (gen.Sites.Any(s => !s.Built))
        {
            var stages = StagesFor(world, gen);
            if (!_edits.Run(world, "Clear town plan", session =>
            {
                NoteGeneratorState(session);
                stages.ClearTownPlan(session);
            })) return;
        }
        _vm.Generate.Planned = [];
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
        if (!gen.Sites.Any(s => !s.Built)) return false;
        if (batch is null && !TownsReady()) return false;
        var g = _vm.Generate;
        var library = _vm.Prefabs;
        var stages = StagesFor(world, gen);
        var cells = TownCellsNow(world);
        var outcome = await RunStageAsync(world, "Build towns", "Building the towns...", canCancel: false,
            (session, _, cancel) => stages.Towns(session, cells, cancel),
            session => NoteGeneratorState(session, $"seed {gen.Towns.Seed}"), batch);
        if (outcome is null)
        {
            TownSiteStage.MarkBuilt(world, library, gen.Sites);
            return false;
        }
        var (run, ran, sw) = outcome;
        var (towns, featuresOut) = run.Result;
        g.Planned = [];
        Map.InvalidateRegion(ran.Bounds);
        Map.InvalidateVisual();
        _prefabTools.Refresh();
        _townTools.Refresh();
        _genTools.Refresh();
        int pois = towns.Sum(t => t.Plan.PoiCount), traders = towns.Sum(t => t.Plan.TraderCount);
        var byName = towns.SelectMany(t => t.Plan.Prefabs).Where(p => library.Find(p.Name) is { IsTrader: true, IsPart: false })
            .GroupBy(p => p.Name.StartsWith("trader_", StringComparison.OrdinalIgnoreCase) ? p.Name[7..] : p.Name, StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase).Select(x => $"{x.Key} {x.Count()}").ToList();
        SetStageStatus(GeneratorStage.TownSites,
            $"Built {towns.Count} towns: {pois:N0} POIs and {traders} traders{(byName.Count > 0 ? $" ({string.Join(", ", byName)})" : "")}, in {sw.Elapsed.TotalSeconds:0.0} s."
            + (featuresOut > 0 ? $" {featuresOut} feature stamp{(featuresOut == 1 ? " was" : "s were")} in the way and came out." : ""),
            $"Built {towns.Count} towns, {pois:N0} POIs, {traders} traders");
        g.RefreshFeatures();
        NoteHighwaysTakenDown(run.Changes);
        ShowRunStatus($"Built {towns.Count} towns in {sw.Elapsed.TotalSeconds:0.0} s. Undo (Ctrl+Z) takes them all down again." + BridgeNote(run.Changes));
        _vm.SelectedTool = EditorTool.Select;
        // Generate all treats an empty town stage as complete.
        return batch is not null || towns.Count > 0;
    }
}
