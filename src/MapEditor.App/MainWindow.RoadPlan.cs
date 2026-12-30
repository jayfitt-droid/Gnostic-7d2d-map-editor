using System.Windows;
using MapEditor.App.Editing;
using MapEditor.Core.Edit;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;

namespace MapEditor.App;

public partial class MainWindow
{
    private async void HighwaysPlan_Click(object sender, RoutedEventArgs e) => await PlanRoadsAsync(reroll: false);
    private async void HighwaysReroll_Click(object sender, RoutedEventArgs e) => await PlanRoadsAsync(reroll: true);
    private async void HighwaysBuild_Click(object sender, RoutedEventArgs e) => await GenerateHighwaysAsync(buildPlan: true);

    private void SelectRoadPlanTool()
    {
        _vm.SelectedTool = EditorTool.RoadPlan;
        Map.Focus();
    }

    private async Task PlanRoadsAsync(bool reroll)
    {
        if (_world is not { } world || RefuseWhileBusy() || _projectSettings.Generator is not { } gen) return;
        await _gameDataLoad;
        if (!CanResumeWorldWork(world)) return;
        var choice = AskAboutUnbuiltTowns(world, gen, buildPlan: false, keepsPlanEdits: reroll && gen.RoadPlan is not null);
        if (choice == MessageBoxResult.Cancel || !CanResumeWorldWork(world)) return;
        bool builtTowns = choice == MessageBoxResult.Yes;
        if (builtTowns && !await BuildTownsAsync()) return;
        await RunRoadPlanningAsync(world, gen, reroll, builtTowns);
    }

    private MessageBoxResult AskAboutUnbuiltTowns(World world, GeneratorSettings gen, bool buildPlan, bool keepsPlanEdits = false)
    {
        if (!TownOutput.HasPlanned(gen)) return MessageBoxResult.No;
        bool hasBuiltTowns = StagesFor(world, gen).ReadRoadTowns().Count > 0;
        if (RoadTownQuestion.Build(gen.Sites, hasBuiltTowns, buildPlan,
                GeneratorStages.RoadPlanNeedsTakeDown(gen), keepsPlanEdits, gen.GroupSites.Count, gen.KeepAreas.Count > 0) is not { } question) return MessageBoxResult.No;

        const string buildFirst = "Build towns, then plan roads";
        if (question.AnywayLabel is { } anywayLabel)
            return ThemedMessageBox.Show(this, question.Content, "Highways", MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question, [buildFirst, anywayLabel, "Cancel"],
                defaultResult: MessageBoxResult.Yes, dismissResult: MessageBoxResult.Cancel);

        var result = ThemedMessageBox.Show(this, question.Content, "Highways", MessageBoxButton.OKCancel,
            MessageBoxImage.Question, [buildFirst, "Cancel"],
            defaultResult: MessageBoxResult.OK, dismissResult: MessageBoxResult.Cancel);
        return result == MessageBoxResult.OK ? MessageBoxResult.Yes : result;
    }

    private async Task<bool> RunRoadPlanningAsync(World world, GeneratorSettings gen, bool reroll, bool afterTownBuild = false)
    {
        if (!CanResumeWorldWork(world)) return false;
        var stages = StagesFor(world, gen);
        if (stages.ReadRoadTowns().Count == 0 && (!reroll || gen.RoadPlan is null))
        {
            const string noTowns = "There are no towns to join. Build towns first.";
            SetStageStatus(GeneratorStage.Highways, noTowns);
            ShowRunStatus(noTowns);
            return false;
        }
        bool takesDown = GeneratorStages.RoadPlanNeedsTakeDown(gen);
        if (takesDown && ThemedMessageBox.Show(this,
                new(reroll ? "Re-roll the road plan?" : "Plan the roads again?", "Undo (Ctrl+Z) puts everything back.")
                {
                    BoxTitle = "The editor will take down the highways, wilderness POIs and spawns placed by Generate"
                        + (gen.KeepAreas.Count > 0 ? " outside the Keep areas." : ".")
                        + (GeneratorStages.TunnelsOnRoads(gen, _projectSettings.Tunnels, world) > 0 ? " The tunnels on those roads go too." : "")
                        + (gen.KeepAreas.Count > 0 ? " " + GenerateSettingsText.KeepAreasStay : ""),
                },
                "Highways", MessageBoxButton.OKCancel, MessageBoxImage.Question, [reroll ? "Re-roll roads" : "Plan roads", "Cancel"]) != MessageBoxResult.OK) return false;
        if (!CanResumeWorldWork(world)) return false;
        int? seed = reroll ? Random.Shared.Next(1, 1_000_000) : null;
        if (seed is { } newSeed && newSeed == gen.Highways.Seed) seed = newSeed % 999_999 + 1;
        GridRect bridgeBounds = GridRect.Empty;
        var outcome = await RunStageAsync(world, reroll ? "Re-roll roads" : "Plan roads", "Planning the roads...", canCancel: true,
            (session, progress, cancel) => stages.PlanRoads(session, seed, progress, cancel, bounds => bridgeBounds = bounds),
            session => NoteGeneratorState(session, $"seed {seed ?? gen.Highways.Seed}"));
        if (!CanResumeWorldWork(world)) return false;
        Map.InvalidateRegion(bridgeBounds.Union(outcome?.Session.Bounds ?? GridRect.Empty));
        if (outcome?.Run.Result is not { } plan) return false;

        if (reroll) _vm.Generate.Seeds.Refresh();
        var (run, _, _) = outcome;
        NoteWildernessTakenDown(run.Changes);
        _prefabTools.Refresh();
        ShowRoadPlanStatus(plan, run.Changes.Kept);
        ShowRunStatus("Roads planned. Check them on the map, then Build. "
            + (takesDown ? "Undo (Ctrl+Z) puts the earlier output back."
                : afterTownBuild ? "Undo (Ctrl+Z) clears the plan. Undo again takes the towns down."
                : "Nothing has changed in the world yet.")
            + BridgeNote(run.Changes));
        SelectRoadPlanTool();
        return true;
    }

    private void HighwaysClear_Click(object sender, RoutedEventArgs e)
    {
        if (_world is not { } world || RefuseWhileBusy() || _projectSettings.Generator is not { RoadPlan: not null } gen) return;
        var stages = StagesFor(world, gen);
        if (!_edits.Run(world, "Clear road plan", stages.ClearRoadPlan)) return;
        SetStageStatus(GeneratorStage.Highways, "Road plan cleared.");
        ShowRunStatus("Road plan cleared. Undo (Ctrl+Z) brings it back.");
    }

    private IReadOnlyList<HighwayStage.Town> ReadRoadPlanTowns() =>
        _world is { } world && _projectSettings.Generator is { } gen && _gameDataLoad.IsCompletedSuccessfully
            ? StagesFor(world, gen).ReadRoadTowns() : [];

    private async Task<HighwayStage.RoadEditContext?> PrepareRoadPlanDragAsync(RoadPlan plan, int? road)
    {
        if (_world is not { } world || _projectSettings.Generator is not { } gen || !CanResumeWorldWork(world)
            || !_gameDataLoad.IsCompletedSuccessfully || !ReferenceEquals(plan, gen.RoadPlan)) return null;
        var stages = StagesFor(world, gen);
        GridRect bridgeBounds = GridRect.Empty;
        HighwayStage.RoadEditContext? context = null;
        try
        {
            try
            {
                await RunBusyAsync(null, canCancel: false, async (_, _, _) =>
                {
                    world.HoldShownPrefabs();
                    try
                    {
                        return context = await Task.Run(() => stages.PrepareRoadEdit(road, bounds => bridgeBounds = bounds));
                    }
                    finally
                    {
                        world.ShowLivePrefabs();
                    }
                });
            }
            finally
            {
                if (ReferenceEquals(_world, world)) Map.InvalidateRegion(bridgeBounds);
            }
            if (!CanResumeWorldWork(world) || !ReferenceEquals(gen.RoadPlan, plan)) return null;
            var ready = context;
            context = null;
            return ready;
        }
        finally
        {
            context?.Dispose();
        }
    }

    private bool CommitRoadPlanDrag(HighwayStage.RoadEditContext context, RoadPlan result, RoadPlanToolController.EditKind kind)
    {
        if (_world is not { } world || !CanResumeWorldWork(world) || _projectSettings.Generator is not { } gen
            || !ReferenceEquals(gen.RoadPlan, context.Source)) return false;
        var stages = StagesFor(world, gen);
        bool applied = false;
        var (editName, status) = kind switch
        {
            RoadPlanToolController.EditKind.JoinTowns => ("Join towns", "Added a road between the towns."),
            RoadPlanToolController.EditKind.JoinTownToRoad => ("Join town to road", "Joined the town to the planned road."),
            _ => ("Change planned route", "Changed the planned route."),
        };
        if (!_edits.Run(world, editName,
            session => applied = stages.ApplyRoadEdit(session, context, result)) || !applied) return false;

        ShowRoadPlanStatus(gen.RoadPlan!);
        ShowRunStatus(status);
        return true;
    }

    private void RemoveSelectedPlannedRoad()
    {
        if (_roadPlanTools.IsDragging || _roadPlanTools.SelectedIndex is not int index || _world is not { } world
            || _projectSettings.Generator is not { RoadPlan: not null } gen) return;
        var stages = StagesFor(world, gen);
        bool removed = false;
        if (!_edits.Run(world, "Remove planned road", session => removed = stages.RemovePlannedRoad(session, index)) || !removed)
            return;
        // Refresh clears the selection when the selected road is no longer in the plan.
        ShowRoadPlanStatus(gen.RoadPlan!);
        ShowRunStatus("Road removed. Undo (Ctrl+Z) brings it back.");
    }

    private void ShowRoadPlanStatus(RoadPlan plan, KeptItems? kept = null)
    {
        var g = _vm.Generate;
        string text = g.RoadPlanSummary + ".";
        if (g.RoadPlanWarning is { } warning) text += " " + warning;
        if (!plan.Notes.IsEmpty) text += " " + string.Join(" ", plan.Notes);
        SetStageStatus(GeneratorStage.Highways, text, kept: kept);
    }
}
