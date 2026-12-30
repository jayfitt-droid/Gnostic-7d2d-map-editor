using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using MapEditor.App.Editing;
using MapEditor.Core.Edit;
using MapEditor.Core.Generate;
using MapEditor.Core.Localization;
using MapEditor.Core.Messages;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Tours;

namespace MapEditor.App;

public partial class MainWindow
{
    // ---- generator ---------------------------------------------------------

    /// <summary>
    /// Shows the open world's generator settings in the Generate panel, making them first for a world that has none
    /// (an opened RWG world, or a project from before the generator).
    /// </summary>
    private void LoadGeneratorSettings(GeneratorPreset? preset = null)
    {
        if (_world is not { } world) return;
        bool hasSavedSettings = _projectSettings.Generator is not null;
        var settings = _projectSettings.Generator ??= GeneratorSettings.ForNewWorld(Random.Shared.Next(1, 1_000_000),
            [EdgeStyle.Land, EdgeStyle.Land, EdgeStyle.Land, EdgeStyle.Land], 35);
        // Fresh settings already use the game's defaults. Keep their feature rows implicit.
        if (preset is not null && !ReferenceEquals(preset, BuiltInPresets.All[0])) settings.ApplyNewWorldPreset(preset, _vm.Mixer);
        if (settings.Towns.Rows.Count == 0) settings.Towns.Rows = TownSiteStage.DefaultRows(_vm.Mixer);
        _townCells = null;
        var g = _vm.Generate;
        const string nothingPlaced = "Ran before and placed nothing.";
        bool RanEmpty(GeneratorStage stage) => GeneratorPlan.Mark(settings, stage) == StageMark.NothingPlaced;

        g.Load(settings, world.Size);
        if (PresetRules.ShownFor(preset, hasSavedSettings) is { } used)
        {
            var listed = g.Presets.FirstOrDefault(p => string.Equals(p.Name, used.Name, StringComparison.OrdinalIgnoreCase));
            if (listed is null) g.Presets.Add(listed = used);
            g.SelectedPreset = listed;
        }
        _vm.SeaLevel = settings.SeaLevel;
        _vm.WaterLevel = settings.SeaLevel;
        g.HasWorld = true;
        g.TerrainStatus = settings.Done.Contains(GeneratorStage.Terrain)
            ? $"Generated before, with seed {settings.Terrain.Seed}."
            : "Not run yet. Generate replaces the whole map's ground, or an area's.";
        TownSiteStage.MarkBuilt(world, _vm.Prefabs, settings.Sites);
        int built = settings.Sites.Count(s => s.Built);
        int builtGroups = TownOutput.Groups(world).Count;
        bool noTowns = built + builtGroups == 0 && !TownOutput.HasPlanned(settings);
        g.TownStatus = noTowns && RanEmpty(GeneratorStage.TownSites) ? nothingPlaced
            : noTowns ? "Not run yet. Plan towns picks the sites; nothing is built until Build."
            : built + builtGroups > 0 ? $"{GenerateSettingsText.TownsAndGroups(built, builtGroups)} built."
            : settings.Sites.Count > 0 ? "Towns planned, not built yet." : "POI groups planned, not built yet.";
        g.RefreshFeatureRows(_vm.Mixer);
        int features = StagePlacementCounts.DrawnFeatureStamps(settings.PlacedFeatures);
        g.FeatureStatus = features > 0 ? $"{features} feature stamp{(features == 1 ? "" : "s")} in the world."
            : "Not run yet. Generate presses lakes, rivers, canyons and craters into the finished ground.";
        int roads = settings.PlacedRoads.Count;
        g.RefreshHighways();
        if (settings.RoadPlan is null)
            g.HighwayStatus = roads > 0
                ? $"{roads} road{(roads == 1 ? "" : "s")} laid, {StagePlacementCounts.RoadKilometres(settings.PlacedRoads):0} km."
                : RanEmpty(GeneratorStage.Highways) ? nothingPlaced
                : "Not run yet. Plan roads joins the built towns with highways.";
        g.Mixer = _vm.Mixer;
        int wild = settings.PlacedWilderness.Count(p => p.Drawn);
        g.WildernessStatus = wild > 0
            ? $"{wild} POI{(wild == 1 ? "" : "s")} placed, {settings.PlacedWilderness.Count(p => p.Road is not null)} with gravel roads."
            : RanEmpty(GeneratorStage.Wilderness) ? nothingPlaced
            : "Not run yet. Generate places wilderness POIs away from the towns, each with a gravel road to the nearest road.";
        g.RefreshWilderness();
        int spawns = settings.PlacedSpawns.Count;
        g.SpawnStatus = spawns > 0
            ? $"{spawns} spawn{(spawns == 1 ? "" : "s")} placed; {world.Spawns.Count} in the world."
            : RanEmpty(GeneratorStage.Spawns) ? nothingPlaced
            : "Not run yet. Generate places spawns by the gravel roads near traders, then tops up to the minimum.";
        g.RefreshSpawns();
        _genTools.Refresh();
    }

    /// <summary>The stage card texts that a user action set and <see cref="PostStageNotes"/> has not yet sent, in stage order.</summary>
    private readonly SortedDictionary<GeneratorStage, string> _stageNotes = [];

    /// <summary>
    /// Sets a stage card's text after a user action, and keeps it for the Messages panel (#360). The card shows
    /// <paramref name="shortLine"/>, or the text's first sentence when it is null. Call <see cref="ShowRunStatus"/> or
    /// <see cref="PostStageNotes"/> after it. Undo, redo and loading a world set the card texts directly, so they post nothing.
    /// </summary>
    private void SetStageStatus(GeneratorStage stage, string text, string? shortLine = null)
    {
        var g = _vm.Generate;
        switch (stage)
        {
            case GeneratorStage.Terrain: g.TerrainStatus = text; g.TerrainStatusShort = shortLine; break;
            case GeneratorStage.TownSites: g.TownStatus = text; g.TownStatusShort = shortLine; break;
            case GeneratorStage.Features: g.FeatureStatus = text; g.FeatureStatusShort = shortLine; break;
            case GeneratorStage.Highways: g.HighwayStatus = text; g.HighwayStatusShort = shortLine; break;
            case GeneratorStage.Wilderness: g.WildernessStatus = text; g.WildernessStatusShort = shortLine; break;
            case GeneratorStage.Spawns: g.SpawnStatus = text; g.SpawnStatusShort = shortLine; break;
        }
        _stageNotes[stage] = text;
        // The same text again skips the status change, but the run may have changed another stage's mark.
        g.RefreshDone();
    }

    /// <summary>Shows a stage action's status bar text, then sends the stage card texts that the action set to the Messages panel.</summary>
    private void ShowRunStatus(string status)
    {
        if (!_vm.Generate.IsBatchRunning) _vm.Status = status;
        PostStageNotes();
    }

    /// <summary>
    /// Sends each stage card text that <see cref="SetStageStatus"/> kept to the Messages panel, in stage order, with the
    /// stage's name before it. The status bar text does not change.
    /// </summary>
    private void PostStageNotes()
    {
        foreach (var (stage, text) in _stageNotes)
            _vm.Messages.Add($"{StageName(stage)}: {text}", MessageKind.Normal, stage.ToString());
        _stageNotes.Clear();
    }

    private static string StageName(GeneratorStage stage) => stage switch
    {
        GeneratorStage.Terrain => "Terrain",
        GeneratorStage.TownSites => "Town sites",
        GeneratorStage.Features => "Features",
        GeneratorStage.Highways => "Highways",
        GeneratorStage.Wilderness => "Wilderness",
        _ => "Spawn points",
    };

    private GeneratorStages StagesFor(World world, GeneratorSettings settings) =>
        new(world, settings, new GeneratorData(_vm.Stamps, _vm.Mixer, _vm.GeneratorPrefabs, _vm.Biomes, _projectSettings.PrefabFacts)
                { Groups = _vm.Generate.InstalledGroups },
            _projectSettings.Bridges, _vm.BridgeWrecks, _projectSettings.Tunnels);

    private async void RepaintBiomes_Click(object sender, RoutedEventArgs e) => await RepaintBiomesAsync();

    private async void BiomeReroll_Click(object sender, RoutedEventArgs e) => await RepaintBiomesAsync(reroll: true);

    private void BiomeDefaults_Click(object sender, RoutedEventArgs e) => _vm.Generate.ResetBiomeDefaults();

    private async Task RepaintBiomesAsync(bool reroll = false)
    {
        if (_world is not { } world || RefuseWhileBusy() || _projectSettings.Generator is not { } gen) return;
        await _gameDataLoad;
        if (!CanResumeWorldWork(world)) return;
        if (world.Biomes is null)
        {
            _vm.Status = LayerPaint.CantPaintBiome(world, BiomeLayout.ForestColor)
                ?? "This world has no biome map. Paint biomes first.";
            return;
        }

        var g = _vm.Generate;
        if (!g.CanRepaintBiomes || (reroll && !g.UsesBiomePattern)) return;
        var seeds = reroll ? GeneratorSeeds.Of(gen) with { Biomes = NextStageSeed(g.Seeds.Biome) } : null;
        var stages = StagesFor(world, gen);
        var mask = gen.BiomeMask?.Clone();
        BiomeHeightResult? result = null;
        GridRect bounds = GridRect.Empty;
        bool ok = await RunBusyAsync("Painting biomes...", canCancel: true, (progress, cancel, _) =>
            _edits.RunInBackgroundAsync(world, reroll ? "Re-roll biomes" : "Repaint biomes", session =>
            {
                result = stages.RepaintBiomes(session, mask, progress, cancel);
                bounds = session.Bounds;
            }, session =>
            {
                NoteGeneratorState(session, seeds is null ? null : $"seed {seeds.Biomes}", seeds);
            }, cancel, _ =>
            {
                if (mask?.Count != gen.BiomeMask?.Count)
                    gen.BiomeMask = mask is { Count: > 0 } ? mask : null;
            }));
        if (!ok || result is null) return;

        _townCells = null;
        Map.InvalidateRegion(bounds);
        _townTools.Refresh();
        SetStageStatus(GeneratorStage.Terrain, result.Summary, result.TownSummary);
        ShowRunStatus(result.Summary);
        // Town types follow the biome, so planned sites are planned again on the new biomes.
        if (TownOutput.HasPlanned(gen)) await ReplanTownsAsync();
    }

    private ErosionSettings _lastErosionSettings = new();

    private async void ErodeWholeMap_Click(object sender, RoutedEventArgs e)
    {
        if (_world is not { } world || !CanResumeWorldWork(world)) return;
        await _gameDataLoad;
        if (!CanResumeWorldWork(world)) return;
        var dialog = new ErodeDialog(_lastErosionSettings, _vm.IsModernTheme) { Owner = this };
        if (dialog.ShowDialog() != true || !CanResumeWorldWork(world)) return;

        _vm.SidePanelTab = MainViewModel.GenerateTab;
        _vm.ShowSidePanel = true;
        _lastErosionSettings = dialog.Settings;
        var settings = _lastErosionSettings with { SeaLevel = _vm.SeaLevel };
        var prefabs = _vm.Prefabs;
        var storedPrefabs = _projectSettings.PrefabFacts;
        var generator = _projectSettings.Generator;
        var changed = await RunBusyAsync("Eroding the whole map...", canCancel: true, (progress, cancel, _) =>
            Erosion.RunWholeMapAsync(_edits, world, prefabs, settings, generator, progress, cancel, storedPrefabs, _vm.Stamps,
                _projectSettings.Bridges, _projectSettings.Tunnels));
        if (!CanResumeWorldWork(world) || changed is not { } bounds) return;
        Map.InvalidateRegion(bounds);
        _townTools.Refresh();
        _vm.Status = bounds.IsEmpty ? "Erosion left the ground unchanged." : "Eroded the whole map.";
    }

    // ---- features --------------------------------------------------------------

    private bool FeaturesReady()
    {
        if (FeatureStage.Order.All(k => _vm.Stamps.WithPrefix(FeatureStage.StampPrefix(k)).Count == 0))
        {
            ThemedMessageBox.Show(this, new("Couldn't find the feature stamps",
                    "Features are made from the game's own lake, river, canyon and crater stamps.") { Body = "Set the game folder under Edit > Game Folder." },
                "Features", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }
        return true;
    }

    private async void FeaturesGenerate_Click(object sender, RoutedEventArgs e) => await GenerateFeaturesAsync();

    private async void FeaturesReroll_Click(object sender, RoutedEventArgs e) =>
        await GenerateFeaturesAsync(reroll: seeds => seeds with { Features = NextStageSeed(seeds.Features) });

    /// <summary>
    /// Runs the features stage in the background as one edit. It replaces the last run's features and keeps features
    /// placed by hand.
    /// </summary>
    private async Task<bool> GenerateFeaturesAsync(GenerationBatch? batch = null, Func<GeneratorSeeds, GeneratorSeeds>? reroll = null)
    {
        if (_world is not { } world || (batch is null && RefuseWhileBusy()) || _projectSettings.Generator is not { } gen) return false;
        await _gameDataLoad;
        if (!CanResumeWorldWork(world, ownsBusyState: batch is not null)) return false;
        if (!FeaturesReady()) return false;
        var g = _vm.Generate;
        g.RefreshFeatureRows(_vm.Mixer);
        var seeds = reroll?.Invoke(GeneratorSeeds.Of(gen));
        int seed = seeds?.Features ?? gen.Features.Seed;
        var stages = StagesFor(world, gen);
        var outcome = await RunStageAsync(world, "Generate features", "Pressing in lakes, rivers, canyons and craters...", canCancel: true,
            (session, progress, cancel) => stages.Features(session, progress, cancel),
            session => NoteGeneratorState(session, $"seed {seed}", seeds), batch);
        g.RefreshFeatures();
        if (outcome is null) return false;
        var (run, ran, sw) = outcome;

        var result = run.Result;
        NoteHighwaysTakenDown(run.Changes);
        var counts = string.Join(", ", StagePlacementCounts.Features(result.Added)
            .Select(f => $"{f.Count} {(f.Count == 1 ? FeatureRowViewModel.NameOf(f.Kind).ToLowerInvariant() : FeatureStage.Plural(f.Kind))}"));
        SetStageStatus(GeneratorStage.Features,
            (counts.Length == 0 ? "Nothing placed" : "Placed " + counts) + $" with seed {seed} in {sw.Elapsed.TotalSeconds:0.0} s."
            + (result.Shortfalls.Count > 0 ? " " + string.Join(" ", result.Shortfalls) : ""),
            counts.Length == 0 ? "Nothing placed" : "Placed " + counts);
        Map.InvalidateRegion(ran.Bounds);
        Map.InvalidateVisual();
        _genTools.Refresh();
        _townTools.Refresh();
        ShowRunStatus($"Features done in {sw.Elapsed.TotalSeconds:0.0} s. Undo (Ctrl+Z) takes them all out again." + BridgeNote(run.Changes));
        if (TownOutput.HasPlanned(gen)) await ReplanTownsAsync(batch);
        return true;
    }

    private void FeaturesDefaults_Click(object sender, RoutedEventArgs e)
    {
        if (_projectSettings.Generator is not { } gen) return;
        gen.Features.Rows = FeatureStage.DefaultRows(_vm.Mixer);
        _vm.Generate.RefreshFeatureRows(_vm.Mixer);
        MarkSettingsChanged();
    }

    private void FeaturesRemove_Click(object sender, RoutedEventArgs e)
    {
        if (_world is not { } world || RefuseWhileBusy() || _projectSettings.Generator is not { } gen || gen.PlacedFeatures.Count == 0) return;
        if (!RemoveFeatures(world, gen, gen.PlacedFeatures, "Remove features", all: true)) return;
        SetStageStatus(GeneratorStage.Features, "Every feature taken out.");
        PostStageNotes();
    }

    private void FeaturesPlace_Click(object sender, RoutedEventArgs e)
    {
        _vm.SelectedTool = EditorTool.Features;
        // The menu gives the focus back to its button when it closes, and the tool's controls need a layout pass
        // before the panel can scroll to them. Input priority comes after both.
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (!_vm.IsFeaturesTool) return;
            FeaturePlaceControls.BringIntoView();
            Map.Focus();
        });
    }

    private void FeatureDrop_Click(object sender, RoutedEventArgs e)
    {
        if (_world is not { } world || RefuseWhileBusy() || _projectSettings.Generator is not { } gen || _vm.Generate.SelectedFeature is not { } f) return;
        RemoveFeatures(world, gen, [f], "Drop feature");
    }

    private bool RemoveFeatures(World world, GeneratorSettings gen, IReadOnlyList<Feature> which, string name, bool all = false)
    {
        var stages = StagesFor(world, gen);
        // What comes out, a long river whole, so the map redraws all of it.
        var chains = which.Where(f => f.Chain != 0).Select(f => f.Chain).ToHashSet();
        var reach = gen.PlacedFeatures.Where(f => which.Contains(f) || f.Chain != 0 && chains.Contains(f.Chain))
            .Aggregate(GridRect.Empty, (r, f) => r.Union(f.Reach(world.Size)));
        if (!_edits.Run(world, name, session =>
            {
                NoteGeneratorState(session);
                if (all) stages.Remove(GeneratorStage.Features, session);
                else stages.DropFeatures(session, which);
            })) return false;
        _vm.Generate.RefreshFeatures();
        Map.InvalidateRegion(reach);
        Map.InvalidateVisual();
        _genTools.Refresh();
        _townTools.Refresh();
        _vm.Status = $"{name}: done. Undo (Ctrl+Z) puts it back.";
        return true;
    }

    /// <summary>The Place features tool: a click on a feature picks it; a click on empty ground places one by hand.</summary>
    private async void FeatureClicked(float x, float z)
    {
        if (_world is not { } world || _vm.IsBusy || _projectSettings.Generator is not { } gen) return;
        var g = _vm.Generate;
        (int cx, int cz) = ((int)(x / FeatureStage.Cell), (int)(z / FeatureStage.Cell));
        // The smallest feature under the click, so one inside a bigger one's box can still be picked.
        var hit = gen.PlacedFeatures.Where(f => f.Drawn && f.Cells.Any(c => c[0] == cx && c[1] == cz)).OrderBy(f => f.Cells.Count).FirstOrDefault();
        if (hit is not null)
        {
            g.SelectedFeature = hit;
            _genTools.Refresh();
            return;
        }
        await _gameDataLoad;
        if (!CanResumeWorldWork(world)) return;
        if (!FeaturesReady()) return;
        g.RefreshFeatureRows(_vm.Mixer);
        var kind = g.PlaceKind;
        if (_vm.Stamps.WithPrefix(FeatureStage.StampPrefix(kind)).Count == 0)
        {
            _vm.Status = $"No {FeatureStage.StampPrefix(kind)} stamps in the game's Data/Stamps.";
            return;
        }
        List<Feature> made = [];
        var (stamps, mixer, library) = (_vm.Stamps, _vm.Mixer, _vm.Prefabs);
        if (!_edits.Run(world, "Place " + FeatureStage.StampPrefix(kind), session =>
            {
                NoteGeneratorState(session);
                made = FeatureStage.PlaceByHand(world, kind, x, z, gen.Features, gen.PlacedFeatures, stamps, mixer, library, StagesFor(world, gen).AllSites(),
                    gen.TerrainPlan, gen.Terrain.BaseHeight, Random.Shared.Next(1, 1_000_000), session, gen.GroundOffset, gen, _projectSettings.Bridges);
                if (made.Any(f => f.Drawn)) GeneratorStages.ClearRoadPlan(gen, session);
            }))
            return;
        if (made.Count == 0)
        {
            _vm.Status = "No river fits there: it needs free ground running downhill.";
            return;
        }
        g.SelectedFeature = made[0];
        g.RefreshFeatures();
        Map.InvalidateRegion(made.Aggregate(GridRect.Empty, (r, f) => r.Union(f.Reach(world.Size))));
        Map.InvalidateVisual();
        _genTools.Refresh();
        _vm.Status = $"Placed a {FeatureStage.StampPrefix(kind)}{(made.Count > 1 ? $" of {made.Count} stamps" : "")}. Undo (Ctrl+Z) takes it out.";
    }

    // ---- highways --------------------------------------------------------------

    /// <summary>Builds the saved plan or runs stage 4 in one edit for Generate all.</summary>
    private async Task<bool> GenerateHighwaysAsync(GenerationBatch? batch = null, bool buildPlan = false)
    {
        if (_world is not { } world || (batch is null && RefuseWhileBusy()) || _projectSettings.Generator is not { } gen) return false;
        await _gameDataLoad;
        if (!CanResumeWorldWork(world, ownsBusyState: batch is not null)) return false;
        var plan = gen.RoadPlan;
        if (buildPlan && plan is null) return false;
        if (batch is null && buildPlan)
        {
            var choice = AskAboutUnbuiltTowns(world, gen, buildPlan: true);
            if (choice == MessageBoxResult.Cancel || !CanResumeWorldWork(world)) return false;
            if (choice == MessageBoxResult.Yes)
                return await BuildTownsAsync() && await RunRoadPlanningAsync(world, gen, reroll: false, afterTownBuild: true);
        }
        var g = _vm.Generate;
        int seed = plan?.Seed ?? gen.Highways.Seed;
        var stages = StagesFor(world, gen);
        var outcome = await RunStageAsync(world, plan is not null ? "Build roads" : "Generate highways", "Laying the highways...", canCancel: true,
            stages.Highways,
            session => NoteGeneratorState(session, $"seed {seed}"), batch);
        if (!CanResumeWorldWork(world, ownsBusyState: batch is not null)) return false;
        g.RefreshHighways();
        g.RefreshWilderness();
        if (outcome is null) return false;
        var (run, _, sw) = outcome;

        var result = run.Result;
        NoteWildernessTakenDown(run.Changes);
        var parts = new List<string>();
        foreach (var (kind, count) in StagePlacementCounts.Highways(result.Added))
        {
            var (one, many) = kind switch
            {
                HighwayKind.Highway => ("highway", "highways"),
                HighwayKind.Ring => ("ring road", "ring roads"),
                HighwayKind.Country => ("country road", "country roads"),
                HighwayKind.JoinUp => ("join-up", "join-ups"),
                HighwayKind.Bridge => ("bridge", "bridges"),
                _ => throw new ArgumentOutOfRangeException(nameof(kind)),
            };
            parts.Add($"{count} {(count == 1 ? one : many)}");
        }
        SetStageStatus(GeneratorStage.Highways,
            (parts.Count == 0 ? "No roads laid" : $"Laid {string.Join(", ", parts)}, {result.Kilometres:0} km,")
            + $" with seed {seed} in {sw.Elapsed.TotalSeconds:0.0} s." + (result.Notes.Count > 0 ? " " + string.Join(" ", result.Notes) : ""),
            parts.Count == 0 ? "No roads laid" : $"{string.Join(", ", parts)}, {result.Kilometres:0} km");
        Map.InvalidateRegion(new GridRect(0, 0, world.Size, world.Size));
        Map.InvalidateVisual();
        // Bridges are prefabs.
        _prefabTools.Refresh();
        _genTools.Refresh();
        _townTools.Refresh();
        ShowRunStatus($"Highways done in {sw.Elapsed.TotalSeconds:0.0} s. Undo (Ctrl+Z) takes them all out again." + BridgeNote(run.Changes));
        return true;
    }

    private void HighwaysRemove_Click(object sender, RoutedEventArgs e)
    {
        if (_world is not { } world || RefuseWhileBusy() || _projectSettings.Generator is not { } gen || gen.PlacedRoads.Count == 0) return;
        var stages = StagesFor(world, gen);
        StageChanges changes = new();
        if (!_edits.Run(world, "Remove highways", session =>
            {
                NoteGeneratorState(session);
                changes = stages.Remove(GeneratorStage.Highways, session);
            })) return;
        NoteWildernessTakenDown(changes);
        _vm.Generate.RefreshHighways();
        SetStageStatus(GeneratorStage.Highways, "Every road this stage laid was taken out.");
        Map.InvalidateRegion(new GridRect(0, 0, world.Size, world.Size));
        Map.InvalidateVisual();
        _prefabTools.Refresh();
        _townTools.Refresh();
        ShowRunStatus("Highways taken out. Undo (Ctrl+Z) puts them back." + BridgeNote(changes));
    }

    /// <summary>The status note for what a stage did to the bridges and tunnels.</summary>
    private static string BridgeNote(StageChanges changes)
    {
        int dropped = changes.BridgesDropped, rebuilt = changes.BridgesRebuilt;
        string tunnels = TunnelText.TakenDown(changes.Tunnels);
        if (dropped > 0)
            return $"{tunnels} {dropped} bridge{(dropped == 1 ? " couldn't" : "s couldn't")} be built again and {(dropped == 1 ? "was" : "were")} dropped.";
        return rebuilt == 0 ? tunnels : $"{tunnels} {rebuilt} bridge{(rebuilt == 1 ? " was" : "s were")} rebuilt on the new ground.";
    }

    private void NoteHighwaysTakenDown(StageChanges changes)
    {
        NoteWildernessTakenDown(changes);
        int count = changes.Highways;
        if (count == 0) return;
        _vm.Generate.RefreshHighways();
        SetStageStatus(GeneratorStage.Highways, $"{count} road{(count == 1 ? " was" : "s were")} taken out as an earlier stage changed. Plan roads makes a new plan.");
    }

    // ---- wilderness POIs and gravel roads ----------------------------------------

    private bool WildernessReady()
    {
        if (!_vm.GeneratorPrefabs.All.Any(p => p.HasTag("wilderness")))
        {
            ThemedMessageBox.Show(this, new("Couldn't find any wilderness POIs", "No enabled prefabs have the wilderness tag.")
                {
                    Body = "Check Edit > Settings... > Prefabs or set the game folder under Edit > Game Folder.",
                },
                "Wilderness POIs", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }
        return true;
    }

    private async void WildernessGenerate_Click(object sender, RoutedEventArgs e) => await GenerateWildernessAsync();

    private async void WildernessReroll_Click(object sender, RoutedEventArgs e) =>
        await GenerateWildernessAsync(reroll: seeds => seeds with { Wilderness = NextStageSeed(seeds.Wilderness) });

    /// <summary>Runs the wilderness stage in the background as one edit: the last run's POIs and roads come out (POIs placed by hand stay) and new ones go in.</summary>
    private async Task<bool> GenerateWildernessAsync(GenerationBatch? batch = null, Func<GeneratorSeeds, GeneratorSeeds>? reroll = null)
    {
        if (_world is not { } world || (batch is null && RefuseWhileBusy()) || _projectSettings.Generator is not { } gen) return false;
        await _gameDataLoad;
        if (!CanResumeWorldWork(world, ownsBusyState: batch is not null)) return false;
        if (!WildernessReady()) return false;
        var g = _vm.Generate;
        var seeds = reroll?.Invoke(GeneratorSeeds.Of(gen));
        int seed = seeds?.Wilderness ?? gen.Wilderness.Seed;
        bool roads = gen.Wilderness.Roads;
        var stages = StagesFor(world, gen);
        var outcome = await RunStageAsync(world, "Generate wilderness", "Placing wilderness POIs...", canCancel: true,
            (session, progress, cancel) => stages.Wilderness(session, progress, cancel),
            session => NoteGeneratorState(session, $"seed {seed}", seeds), batch);
        g.RefreshWilderness();
        if (outcome is null) return false;
        var (run, _, sw) = outcome;

        var result = run.Result;
        NoteSpawnsTakenDown(run.Changes.Spawns);
        int placedByHand = gen.PlacedWilderness.Count(p => p.ByHand);
        SetStageStatus(GeneratorStage.Wilderness,
            $"Placed {result.Added.Count} POIs ({result.Prefabs:N0} prefabs){(placedByHand > 0 ? $", kept {placedByHand} placed" : "")}, "
            + (roads ? $"{result.Roads} gravel roads, {result.RoadKilometres:0} km," : "no roads,")
            + $" with seed {seed} in {sw.Elapsed.TotalSeconds:0.0} s." + (result.Notes.Count > 0 ? " " + string.Join(" ", result.Notes) : ""),
            $"{result.Added.Count} POIs, " + (roads ? $"{result.Roads} gravel roads, {result.RoadKilometres:0} km" : "no roads"));
        Map.InvalidateRegion(new GridRect(0, 0, world.Size, world.Size));
        Map.InvalidateVisual();
        _prefabTools.Refresh();
        _genTools.Refresh();
        _townTools.Refresh();
        ShowRunStatus($"Wilderness done in {sw.Elapsed.TotalSeconds:0.0} s. Undo (Ctrl+Z) takes it all out again." + BridgeNote(run.Changes));
        return true;
    }

    private void WildernessDefaults_Click(object sender, RoutedEventArgs e)
    {
        if (_projectSettings.Generator is not { } gen) return;
        int seed = gen.Wilderness.Seed;
        gen.Wilderness = new WildernessOptions { Seed = seed };
        _vm.Generate.Refresh();
        MarkSettingsChanged();
    }

    private void WildernessRemove_Click(object sender, RoutedEventArgs e)
    {
        if (_world is not { } world || RefuseWhileBusy() || _projectSettings.Generator is not { } gen || gen.PlacedWilderness.Count == 0) return;
        const string name = "Remove wilderness POIs";
        var reach = PoiReach(world, gen.PlacedWilderness);
        var stages = StagesFor(world, gen);
        StageChanges changes = new();
        EditSession? ran = null;
        if (!_edits.Run(world, name, session =>
            {
                ran = session;
                NoteGeneratorState(session);
                changes = stages.Remove(GeneratorStage.Wilderness, session);
            })) return;
        NoteSpawnsTakenDown(changes.Spawns);
        _vm.Generate.RefreshWilderness();
        // The gravel road banks reach further than the road points, so redraw all the session touched too.
        Map.InvalidateRegion(ran is null ? reach : reach.Union(ran.Bounds));
        Map.InvalidateVisual();
        _prefabTools.Refresh();
        _genTools.Refresh();
        _townTools.Refresh();
        SetStageStatus(GeneratorStage.Wilderness, "Every POI and gravel road this stage placed was taken out.");
        ShowRunStatus($"{name}: done. Undo (Ctrl+Z) puts it back." + BridgeNote(changes));
    }

    /// <summary>What POIs and their roads can have changed on the map.</summary>
    private GridRect PoiReach(World world, IEnumerable<WildernessPoi> pois)
    {
        var r = GridRect.Empty;
        foreach (var p in pois)
        {
            if (_vm.Prefabs.Find(p.Name) is { } info)
            {
                var f = PrefabPlacer.Footprint(world, info, p.X, p.Z, p.Rotation);
                r = r.Union(new GridRect(f.X0 - 40, f.Z0 - 40, f.X1 + 40, f.Z1 + 40));
            }
            if (p.Road is { } road)
                foreach (var pt in road.Points) r = r.Union(new GridRect((int)pt[0] - 30, (int)pt[1] - 30, (int)pt[0] + 30, (int)pt[1] + 30));
        }
        return r.Clamp(world.Size, world.Size);
    }

    private void NoteWildernessTakenDown(StageChanges changes)
    {
        NoteSpawnsTakenDown(changes.Spawns);
        int count = changes.Wilderness;
        if (count == 0) return;
        _vm.Generate.RefreshWilderness();
        _prefabTools.Refresh();
        SetStageStatus(GeneratorStage.Wilderness, $"{count} wilderness POI{(count == 1 ? " was" : "s were")} taken out as an earlier stage changed; Generate places them again.");
    }

    // ---- stage 6: spawns ----------------------------------------------------------

    private void NoteSpawnsTakenDown(int count)
    {
        if (count == 0) return;
        _vm.Generate.RefreshSpawns();
        _prefabTools.Refresh();
        SetStageStatus(GeneratorStage.Spawns, $"{count} spawn{(count == 1 ? " was" : "s were")} taken out as an earlier stage changed; Generate places them again.");
    }

    private async void SpawnsGenerate_Click(object sender, RoutedEventArgs e) => await GenerateSpawnsAsync();

    private async void SpawnsReroll_Click(object sender, RoutedEventArgs e) =>
        await GenerateSpawnsAsync(reroll: seeds => seeds with { Spawns = NextStageSeed(seeds.Spawns) });

    /// <summary>Runs the spawns stage as one edit: the last run's spawns come out (hand-placed ones stay) and new ones go in.</summary>
    private async Task<bool> GenerateSpawnsAsync(GenerationBatch? batch = null, Func<GeneratorSeeds, GeneratorSeeds>? reroll = null)
    {
        if (_world is not { } world || (batch is null && RefuseWhileBusy()) || _projectSettings.Generator is not { } gen) return false;
        await _gameDataLoad;
        if (!CanResumeWorldWork(world, ownsBusyState: batch is not null)) return false;
        var g = _vm.Generate;
        var seeds = reroll?.Invoke(GeneratorSeeds.Of(gen));
        int seed = seeds?.Spawns ?? gen.Spawns.Seed;
        var stages = StagesFor(world, gen);
        var outcome = await RunStageAsync(world, "Generate spawns", "Placing spawn points...", canCancel: false,
            (session, _, cancel) => stages.Spawns(session, cancel),
            session => NoteGeneratorState(session, $"seed {seed}", seeds), batch);
        g.RefreshSpawns();
        if (outcome is null) return false;
        var (run, _, sw) = outcome;

        var result = run.Result;
        SetStageStatus(GeneratorStage.Spawns,
            $"Placed {result.Added} spawns ({result.ByRoad} by gravel roads, {result.TopUp} topping up)"
            + (result.Kept > 0 ? $", kept {result.Kept} already there" : "")
            + $"; {world.Spawns.Count} in all, {result.Traders} traders, seed {seed}."
            + (result.Notes.Count > 0 ? " " + string.Join(" ", result.Notes) : ""),
            $"{world.Spawns.Count} spawns ({result.ByRoad} by roads, {result.TopUp} top-up" + (result.Kept > 0 ? $", {result.Kept} kept" : "") + ")");
        Map.InvalidateVisual();
        _prefabTools.Refresh();
        ShowRunStatus($"Spawns done in {sw.Elapsed.TotalSeconds:0.0} s. Undo (Ctrl+Z) takes them out again.");
        RecordTourAction(TourCondition.SpawnStageRan);
        return true;
    }

    private void SpawnsDefaults_Click(object sender, RoutedEventArgs e)
    {
        if (_projectSettings.Generator is not { } gen) return;
        int seed = gen.Spawns.Seed;
        // The starter-trader tick is the editor's own, not a game setting, so it stays.
        gen.Spawns = new SpawnOptions { Seed = seed, NearStarterTrader = gen.Spawns.NearStarterTrader };
        _vm.Generate.Refresh();
        MarkSettingsChanged();
    }

    private void SpawnsRemove_Click(object sender, RoutedEventArgs e)
    {
        if (_world is not { } world || RefuseWhileBusy() || _projectSettings.Generator is not { } gen || gen.PlacedSpawns.Count == 0) return;
        var stages = StagesFor(world, gen);
        int n = 0;
        if (!_edits.Run(world, "Remove spawns", session =>
            {
                NoteGeneratorState(session);
                n = stages.Remove(GeneratorStage.Spawns, session).Spawns;
            })) return;
        _vm.Generate.RefreshSpawns();
        SetStageStatus(GeneratorStage.Spawns, $"Took out the {n} spawn{(n == 1 ? "" : "s")} this stage placed; {world.Spawns.Count} left.");
        Map.InvalidateVisual();
        _prefabTools.Refresh();
        ShowRunStatus("Spawns taken out. Undo (Ctrl+Z) puts them back.");
    }

    /// <summary>
    /// Saves the generator's Done marks, plans and status lines in a generator edit's undo step, so undo and redo
    /// bring them back with the ground (#15). Call it on the UI thread before the stage runs. For a Coast Re-roll,
    /// the returned action records the final biome choice before commit.
    /// </summary>
    private Action? NoteGeneratorState(EditSession session, string? historyDetail = null, GeneratorSeeds? seeds = null)
    {
        session.HistoryDetail = historyDetail;
        var g = _vm.Generate;
        if (seeds is null)
        {
            if (_projectSettings.Generator is { } gen) GeneratorUndoState.Touch(session, gen, g);
            return null;
        }
        var settings = g.Settings;
        bool coastChanged = seeds.Coast != settings.Terrain.Shape.Seed;
        var recordBiomeChoice = GeneratorEditState.Reroll(session, settings, seeds);
        GeneratorUndoState.TouchPanel(session, g);
        if (coastChanged) g.RefreshLandShape(layoutChanged: true);
        g.Seeds.Refresh();
        return recordBiomeChoice;
    }

    private static int NextStageSeed(int current)
    {
        int seed;
        do { seed = Random.Shared.Next(1, 1_000_000); }
        while (seed == current);
        return seed;
    }

    /// <summary>Generator settings changed (a preset, a seed): the project has something new to save.</summary>
    private void MarkSettingsChanged()
    {
        if (_document.MarkSettingsChanged()) UpdateTitle();
    }

    private void Generate_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        _vm.SidePanelTab = MainViewModel.GenerateTab;
        _vm.ShowSidePanel = true;
    }

    private void GenerateNewWorldSeed_Click(object sender, RoutedEventArgs e) =>
        _vm.Generate.Seeds.World = Random.Shared.Next(1, 1_000_000);

    private void GenerateSelectArea_Click(object sender, RoutedEventArgs e)
    {
        _vm.Generate.IsArea = true;
        _vm.SelectedTool = EditorTool.GenerateArea;
        Map.Focus();
    }

    private void GenerateCancel_Click(object sender, RoutedEventArgs e) => _generateCancel?.Cancel();

    private async void TerrainGenerate_Click(object sender, RoutedEventArgs e) => await GenerateTerrainAsync();

    private async void TerrainReroll_Click(object sender, RoutedEventArgs e) =>
        await GenerateTerrainAsync(reroll: seeds => seeds with { Terrain = NextStageSeed(seeds.Terrain) });

    private async void CoastReroll_Click(object sender, RoutedEventArgs e) =>
        await GenerateTerrainAsync(reroll: seeds => seeds with { Coast = NextStageSeed(seeds.Coast) });

    /// <summary>
    /// Runs the terrain stage in the background as one edit: the whole map, or the area picked in the panel. Cancel
    /// rolls it back.
    /// </summary>
    private async Task<bool> GenerateTerrainAsync(LandDrawing? drawing = null, GenerationBatch? batch = null,
        Func<GeneratorSeeds, GeneratorSeeds>? reroll = null)
    {
        if (_world is not { } world || (batch is null && RefuseWhileBusy())) return false;
        await _gameDataLoad;
        if (!CanResumeWorldWork(world, ownsBusyState: batch is not null)) return false;
        var g = _vm.Generate;
        string action = drawing is null ? "Generate terrain" : "Build World";
        if (drawing is null && !g.CanGenerateLandShape)
        {
            _vm.Status = "Click Edit land to draw the land first.";
            return false;
        }
        if (drawing is null && !TerrainStampsReady()) return false;
        if (world.Biomes is null)
        {
            _vm.Status = "This world has no biome map. Paint biomes first.";
            return false;
        }
        GridRect? area = drawing is not null || batch is not null || g.WholeMap ? null : g.Area;
        if (drawing is null && batch is null && !g.WholeMap && area is null)
        {
            _vm.Status = "Select an area first: press Select area in the Generate panel, then drag on the map.";
            return false;
        }

        var library = _vm.Prefabs;
        // New ground clears the later stages: built towns come down in the same edit. After a whole-map run the town
        // plan is cleared; an area run drops the sites in the area and its blend band (#348).
        var gen = _projectSettings.Generator;
        int builtTowns = gen?.Sites.Count(s => s.Built) ?? 0;
        bool hasFeatures = gen?.PlacedFeatures.Any(f => f.Drawn) == true;
        bool hasRoads = gen?.PlacedRoads.Count > 0;
        bool hasWild = gen?.PlacedWilderness.Any(p => p.Drawn) == true;
        // Nothing built stays on new ground: POIs and towns from other tools, roads and spawn points come down too (#302).
        var region = TerrainStage.RunRegion(area, world.Size);
        bool hasOther = TerrainStage.HasBuilt(world, library, region)
                        || _projectSettings.Bridges.Any(b => BridgeTool.Near(b, region, world.Size));
        bool hasTunnels = GeneratorStages.TunnelsOnRoads(gen, _projectSettings.Tunnels, world) > 0
                          || _projectSettings.Tunnels.Any(t => TunnelTakeDown.Touches(t, region));
        bool plannedToClear = area is null && gen?.Sites.Any(s => !s.Built) == true;
        // The stage's own groups come down with the towns; groups placed by hand stay.
        List<PlacedPoiGroup> groupsDown = gen is null ? [] : TownOutput.GroupsUnder(world, library, area is null ? null : region);
        int groupSites = gen is null ? 0 : area is null ? gen.GroupSites.Count : StagesFor(world, gen).GroupSitesUnder(region).Count;
        // The same sites as the run takes down or drops (#321).
        var areaSites = area is null ? null : gen is null ? [] : TownSiteStage.UnderNewGround(gen.Sites, region);
        // A run takes down all the Spawn points stage's spawn points, also outside the area (#321).
        bool spawnsLater = area is not null && gen?.PlacedSpawns.Count > 0;
        var question = TerrainRunQuestion.Build(new(world.Name, builtTowns, plannedToClear, areaSites,
            hasFeatures, hasRoads, hasWild, spawnsLater, hasOther,
            world.Prefabs.Any(p => p.Group is { } placed && !groupsDown.Contains(placed)))
            { BuildsWorld = drawing is not null, BuiltGroups = groupsDown.Count, PlannedGroups = groupSites, HasTunnels = hasTunnels });
        if (question is not null && ThemedMessageBox.Show(this, question,
                drawing is null ? "Generate Terrain" : action, MessageBoxButton.OKCancel, MessageBoxImage.Question, [action, "Cancel"],
                artwork: drawing is null ? MessageArtwork.Mountains : MessageArtwork.OfKind) != MessageBoxResult.OK)
            return false;
        if (!CanResumeWorldWork(world, ownsBusyState: batch is not null)) return false;
        var seeds = reroll?.Invoke(GeneratorSeeds.Of(g.Settings));
        var options = g.Settings.Terrain.Clone();
        bool coastReroll = seeds is not null && options.Shape.Seed != seeds.Coast;
        if (seeds is not null)
        {
            options.Seed = seeds.Terrain;
            options.Shape.Seed = seeds.Coast;
            options.Erosion = options.Erosion with { Seed = seeds.Erosion };
        }
        var drawingBefore = g.Settings.Terrain.Shape.Drawing;
        if (drawing is not null) options.Shape.Drawing = drawing;
        string seedDetail = coastReroll ? $"coast seed {options.Shape.Seed}" : $"seed {options.Seed}";
        var stages = StagesFor(world, g.Settings);
        Action? recordBiomeChoice = null;
        var outcome = await RunStageAsync(world, action,
            drawing is not null ? "Building the world..." : area is null ? "Generating the terrain..." : "Generating the terrain in the area...",
            canCancel: true,
            (session, progress, cancel) => stages.Terrain(session, options, area, buildingWorld: drawing is not null,
                progress: progress, cancel: cancel),
            session =>
            {
                // The drawing stays in the settings after undo, so undoing Build World can go back to Land mode with it.
                session.BuildsWorld = drawing is not null;
                recordBiomeChoice = NoteGeneratorState(session, drawing is null ? seedDetail
                    : $"{drawing.Boxes.Count} land {(drawing.Boxes.Count == 1 ? "box" : "boxes")}"
                        + (drawing.Strokes.Count == 0 ? "" : $", {drawing.Strokes.Count} {(drawing.Strokes.Count == 1 ? "stroke" : "strokes")}")
                        + (drawing.Masks.Count == 0 ? "" : $", {drawing.Masks.Count} {(drawing.Masks.Count == 1 ? "trace" : "traces")}"), seeds);
                if (drawing is not null) g.Settings.Terrain.Shape.Drawing = drawing;
            }, batch, _ =>
            {
                if (recordBiomeChoice is null) return;
                // The generated land can change which biome choices are available.
                try { g.ShapeChanged(); }
                finally { recordBiomeChoice(); }
            });
        if (outcome is null)
        {
            // A cancelled or failed run rolled the towns back up. The drawing was not built, so the settings keep the old one.
            if (drawing is not null) g.Settings.Terrain.Shape.Drawing = drawingBefore;
            if (gen is not null) TownSiteStage.MarkBuilt(world, library, gen.Sites);
            g.RefreshFeatures();
            return false;
        }
        if (drawing is not null) _document.MarkLandBuilt(drawingBefore, drawing);
        g.RefreshFeatures();
        var (run, ran, sw) = outcome;
        var (result, sitesCleared, sitesUnusable, built) = run.Result;
        int featuresOut = run.Changes.Features, takenDown = run.Changes.Towns;
        NoteHighwaysTakenDown(run.Changes);
        if (featuresOut > 0)
            SetStageStatus(GeneratorStage.Features, $"{featuresOut} feature stamp{(featuresOut == 1 ? " was" : "s were")} taken out for the new ground; Generate presses them in again.");
        g.LastPlan = result.Plan;
        if (recordBiomeChoice is null) g.ShapeChanged();
        _townCells = null;
        int groupsTakenDown = run.Changes.Groups, groupsCleared = run.Result.GroupSitesCleared;
        if (takenDown > 0 || sitesCleared > 0 || sitesUnusable > 0 || groupsTakenDown > 0 || groupsCleared > 0)
        {
            string dropped = sitesUnusable > 0
                ? $" {sitesUnusable} planned town{(sitesUnusable == 1 ? " was" : "s were")} dropped because {(sitesUnusable == 1 ? "its" : "their")} ground is now water, mountains or radiation."
                : "";
            string down = takenDown + groupsTakenDown > 0
                ? GenerateSettingsText.TownsDown(takenDown, groupsTakenDown, "taken down") + " for the new ground. " : "";
            SetStageStatus(GeneratorStage.TownSites, area is null
                ? down + "Town plan cleared for the new ground; Plan towns picks new sites." + dropped
                : (AreaTownsDown(takenDown, sitesCleared, groupsTakenDown, groupsCleared) + dropped).Trim());
        }
        // The planned outlines show only the sites left: none, and Build is off, when no unbuilt site is left (#250).
        if (gen is null || !TownOutput.HasPlanned(gen)) g.HidePlan();
        string where = area is null ? "the whole map" : "the area";
        string biomesNote = run.Result.BiomeBands is { } bands ? $" {bands.Summary}"
            : result.BiomesPlanned ? " The biomes were planned again for the land." : "";
        SetStageStatus(GeneratorStage.Terrain, $"Generated {where} with {seedDetail}: {result.Stamps:N0} stamps in {sw.Elapsed.TotalSeconds:0.0} s.{biomesNote}",
            $"Generated {where}, {result.Stamps:N0} stamps");
        if (drawing is not null)
        {
            g.RefreshDone();
            g.Refresh();
            ExitLandMode();
        }
        Map.InvalidateRegion(ran.Bounds);
        Map.InvalidateVisual();
        _prefabTools.Refresh();
        _townTools.Refresh();
        _genTools.Refresh();
        ShowRunStatus($"Generated the terrain for {where} in {sw.Elapsed.TotalSeconds:0.0} s.{biomesNote} Undo (Ctrl+Z) puts the old ground back."
                      + BuiltNote(built)
                      + BridgeNote(run.Changes));
        if (gen is not null && TownOutput.HasPlanned(gen)) await ReplanTownsAsync(batch);
        return true;
    }

    private bool TerrainStampsReady()
    {
        var stamps = _vm.Stamps;
        if (stamps.WithPrefix("plains").Count + stamps.WithPrefix("hills").Count + stamps.WithPrefix("mountains").Count > 0)
            return true;
        ThemedMessageBox.Show(this, new("Couldn't find the terrain stamps", "The terrain is made from the game's own stamps.")
            {
                Body = "Set the game folder under Edit > Game Folder.",
            },
            "Generate Terrain", MessageBoxButton.OK, MessageBoxImage.Information);
        return false;
    }

    /// <summary>The Towns status after an area terrain run that took towns down or dropped planned ones (#348).</summary>
    private static string AreaTownsDown(int takenDown, int plannedDropped, int groupsDown, int groupsDropped)
    {
        string down = GenerateSettingsText.TownsDown(takenDown, groupsDown, "taken down");
        string planned = GenerateSettingsText.TownsDown(plannedDropped, groupsDropped, "dropped", "planned");
        string both = down.Length > 0 && planned.Length > 0 ? $"{down} and {planned}" : down + planned;
        return both.Length == 0 ? "" : $"{both} for the new ground." + (takenDown + plannedDropped > 0 ? " To put a town there, use the Town tool." : "")
            + (groupsDown + groupsDropped > 0 ? " To put a POI group there, use the Prefabs tab." : "");
    }

    /// <summary>The status note for what else a terrain run took down: other POIs, bridges, spawn points and roads (#302).</summary>
    private static string BuiltNote(BuiltTakenDown built)
    {
        var parts = new List<string>();
        if (built.Prefabs > 0) parts.Add(built.Prefabs == 1 ? "1 other POI" : $"{built.Prefabs:N0} other POIs and street tiles");
        if (built.Bridges > 0) parts.Add(built.Bridges == 1 ? "1 bridge" : $"{built.Bridges:N0} bridges");
        if (built.Spawns > 0) parts.Add(built.Spawns == 1 ? "1 spawn point" : $"{built.Spawns:N0} spawn points");
        if (built.Roads) parts.Add("the roads");
        if (parts.Count == 0) return "";
        string list = parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1];
        bool one = parts.Count == 1 && (built.Prefabs == 1 || built.Bridges == 1 || built.Spawns == 1);
        return $" {char.ToUpperInvariant(list[0])}{list[1..]} {(one ? "was" : "were")} taken down for the new ground.";
    }
}
