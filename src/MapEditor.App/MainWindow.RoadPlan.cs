using System.Windows;
using MapEditor.App.Editing;
using MapEditor.Core.Edit;
using MapEditor.Core.Generate;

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
        var stages = StagesFor(world, gen);
        if (stages.ReadRoadTowns().Count == 0 && (!reroll || gen.RoadPlan is null))
        {
            const string noTowns = "There are no towns to join. Build towns first.";
            SetStageStatus(GeneratorStage.Highways, noTowns);
            ShowRunStatus(noTowns);
            return;
        }
        bool takesDown = GeneratorStages.RoadPlanNeedsTakeDown(gen);
        if (takesDown && ThemedMessageBox.Show(this,
                "The editor will take down the highways, wilderness POIs and spawns placed by Generate.\n\n"
                + $"{(reroll ? "Re-roll the road plan?" : "Plan the roads again?")} Undo (Ctrl+Z) puts everything back.",
                "Highways", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        if (!CanResumeWorldWork(world)) return;
        int? seed = reroll ? Random.Shared.Next(1, 1_000_000) : null;
        if (seed is { } newSeed && newSeed == gen.Highways.Seed) seed = newSeed % 999_999 + 1;
        GridRect bridgeBounds = GridRect.Empty;
        var outcome = await RunStageAsync(world, reroll ? "Re-roll roads" : "Plan roads", "Planning the roads...", canCancel: true,
            (session, progress, cancel) => stages.PlanRoads(session, seed, progress, cancel, bounds => bridgeBounds = bounds),
            session => NoteGeneratorState(session, $"seed {seed ?? gen.Highways.Seed}"));
        if (!CanResumeWorldWork(world)) return;
        Map.InvalidateRegion(bridgeBounds.Union(outcome?.Session.Bounds ?? GridRect.Empty));
        if (outcome?.Run.Result is not { } plan) return;

        var (run, _, _) = outcome;
        NoteWildernessTakenDown(run.Changes);
        _prefabTools.Refresh();
        ShowRoadPlanStatus(plan);
        ShowRunStatus("Roads planned. Check them on the map, then Build. "
            + (takesDown ? "Undo (Ctrl+Z) puts the earlier output back." : "Nothing has changed in the world yet.")
            + BridgeNote(run.Changes));
        SelectRoadPlanTool();
    }

    private void HighwaysClear_Click(object sender, RoutedEventArgs e)
    {
        if (_world is not { } world || RefuseWhileBusy() || _projectSettings.Generator is not { RoadPlan: not null } gen) return;
        var stages = StagesFor(world, gen);
        if (!_edits.Run(world, "Clear road plan", stages.ClearRoadPlan)) return;
        SetStageStatus(GeneratorStage.Highways, "Road plan cleared.");
        ShowRunStatus("Road plan cleared. Undo (Ctrl+Z) brings it back.");
        if (_vm.SelectedTool == EditorTool.RoadPlan) _vm.SelectedTool = EditorTool.Select;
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

    private void ToggleSelectedPlannedRoad()
    {
        if (_roadPlanTools.IsDragging || _roadPlanTools.SelectedIndex is not int index || _world is not { } world
            || _projectSettings.Generator is not { RoadPlan: { } plan } gen) return;
        var stages = StagesFor(world, gen);
        bool removed = plan.Roads[index].Removed;
        if (!_edits.Run(world, removed ? "Add planned road" : "Remove planned road", session => stages.TogglePlannedRoad(session, index)))
            return;
        _roadPlanTools.SelectRoad(index);
        ShowRoadPlanStatus(gen.RoadPlan!);
        ShowRunStatus(removed ? "Road restored to the plan." : "Road removed. Press Del again to restore it.");
    }

    private void ShowRoadPlanStatus(RoadPlan plan)
    {
        var g = _vm.Generate;
        string text = g.RoadPlanSummary + ".";
        if (g.RoadPlanWarning is { } warning) text += " " + warning;
        if (!plan.Notes.IsEmpty) text += " " + string.Join(" ", plan.Notes);
        SetStageStatus(GeneratorStage.Highways, text);
    }
}
