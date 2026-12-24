using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using MapEditor.App.Editing;
using MapEditor.Core.Generate;
using MapEditor.Core.Messages;
using MapEditor.Core.Ops;
using MapEditor.Core.Tours;

namespace MapEditor.App;

public partial class MainWindow
{
    private TourRunner? _tour;
    private bool _showingTourOffer;
    private bool _tourUpdateQueued;
    private readonly HashSet<TourCondition> _tourActions = [];
    private FrameworkElement? _lastDynamicTourTarget;
    private TourTipContent? _shownTourTip;

    private void InitializeTours()
    {
        TourTip.BackRequested += (_, _) =>
        {
            _tour?.Back();
            ShowTourStep();
        };
        TourTip.NextRequested += (_, _) =>
        {
            if (_showingTourOffer)
            {
                SaveTourOfferChoice(started: true);
                StartTour(GuidedTours.DrawIslands);
                return;
            }
            _tour?.Next();
            ShowTourStep();
        };
        TourTip.CloseRequested += (_, _) =>
        {
            if (_showingTourOffer) SaveTourOfferChoice(started: false);
            EndTour();
        };
        _edits.Committed += (_, _) => QueueTourUpdate();
        _landTools.HistoryChanged += (_, _) => QueueTourUpdate();
        _landTools.PropertyChanged += TourViewChanged;
        _landTools.PictureTraced += (_, _) => RecordTourAction(TourCondition.PictureTraced);
        _tools.ToolEditCommitted += (_, tool) => RecordTourAction(tool switch
        {
            EditorTool.Raise => TourCondition.Raised,
            EditorTool.Smooth => TourCondition.Smoothed,
            EditorTool.Road => TourCondition.RoadDrawn,
            _ => TourCondition.None,
        });
        _townTools.TownBuilt += (_, _) => RecordTourAction(TourCondition.TownBuilt);
        _prefabTools.PrefabMoved += (_, _) => RecordTourAction(TourCondition.PrefabMoved);
        _prefabTools.PrefabReplaced += (_, _) => RecordTourAction(TourCondition.PrefabReplaced);
        _vm.PropertyChanged += TourViewChanged;
        _vm.Generate.PropertyChanged += TourViewChanged;
        RootDock.LayoutUpdated += (_, _) =>
        {
            if (TourTip.IsVisible) PositionTourTip();
        };
    }

    private void DrawIslandsTour_Click(object sender, RoutedEventArgs e) => StartTour(GuidedTours.DrawIslands);
    private void StagesAndToolsTour_Click(object sender, RoutedEventArgs e) => StartTour(GuidedTours.StagesAndTools);
    private void TracePictureTour_Click(object sender, RoutedEventArgs e) => StartTour(GuidedTours.TracePicture);
    private void ChangeWorldTour_Click(object sender, RoutedEventArgs e) => StartTour(GuidedTours.ChangeWorld);

    private void StartTour(Tour tour)
    {
        if (_vm.Generate.IsRunning) return;
        EndTour();
        _tour = new TourRunner(tour, TourConditionHolds);
        ShowTourStep();
    }

    private void EndTour()
    {
        _tour?.Close();
        _tour = null;
        _showingTourOffer = false;
        _tourActions.Clear();
        HideTourTip();
    }

    private void HideTourTip()
    {
        bool tipHadFocus = TourTip.IsKeyboardFocusWithin;
        TourTip.Visibility = Visibility.Collapsed;
        if (tipHadFocus) Map.Focus();
    }

    private void TourWorldChanging(bool creating)
    {
        if (_tour?.Current?.Target.MatchesWorldChange(creating) != true) EndTour();
    }

    private void TourWorldReady(bool offerTour)
    {
        if (_world is null) return;
        if (_tour is not null)
        {
            UpdateTour();
        }
        else if (offerTour && TourOffer.ShouldShow(_settings.TourOfferDismissed))
        {
            _showingTourOffer = true;
            TourTip.ShowOffer();
            PositionTourTip();
        }
    }

    private void SaveTourOfferChoice(bool started)
    {
        bool dismissed = TourOffer.IsDismissed(_settings.TourOfferDismissed, started, TourTip.SuppressOffer);
        if (dismissed == _settings.TourOfferDismissed) return;
        _settings.TourOfferDismissed = dismissed;
        if (!_settings.Save()) _vm.Report("Couldn't save the tour setting. Details are in crash.log.", MessageKind.Warning);
    }

    private void RecordTourAction(TourCondition action)
    {
        if (_tour is not null && action != TourCondition.None && _tourActions.Add(action)) QueueTourUpdate();
    }

    private bool TourConditionHolds(TourCondition condition) => condition switch
    {
        TourCondition.WorldOpen => _world is not null,
        TourCondition.DrawnWorldOpen => _world is not null && _projectSettings.Generator?.Terrain.Shape is { Kind: LandShapeKind.Drawn },
        TourCondition.OutsideLandMode => !_vm.IsLandMode,
        TourCondition.LandBoxDrawn => _vm.IsLandMode && _landTools.BoxNames.Count > 0,
        TourCondition.DrawnTerrainBuilt => !_vm.IsLandMode && _vm.Generate.TerrainDone &&
            _projectSettings.Generator?.Terrain.Shape is { Kind: LandShapeKind.Drawn, Drawing: not null },
        TourCondition.PictureImported => _landTools.HasPicture,
        _ when TourStageConditions.StageFor(condition) is { } stage =>
            _world is not null && TourStageConditions.StageRan(_vm.Generate.Settings, stage),
        _ => _tourActions.Contains(condition),
    };

    private void TourViewChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender == _vm.Generate && e.PropertyName == nameof(GenerateViewModel.IsRunning))
        {
            if (_showingTourOffer && !TourOffer.StaysOpen(_vm.Generate.IsRunning))
            {
                SaveTourOfferChoice(started: false);
                EndTour();
            }
            else
            {
                TourTip.SetNavigationEnabled(!_vm.Generate.IsRunning);
            }
        }
        if (e.PropertyName is nameof(MainViewModel.IsLandMode) or nameof(MainViewModel.IsBusy)
            or nameof(GenerateViewModel.TerrainDone) or nameof(GenerateViewModel.TownDone)
            or nameof(GenerateViewModel.FeatureDone) or nameof(GenerateViewModel.HighwayDone)
            or nameof(GenerateViewModel.WildernessDone) or nameof(GenerateViewModel.SpawnDone)
            or nameof(GenerateViewModel.TerrainNothingPlaced) or nameof(GenerateViewModel.TownNothingPlaced)
            or nameof(GenerateViewModel.FeatureNothingPlaced) or nameof(GenerateViewModel.HighwayNothingPlaced)
            or nameof(GenerateViewModel.WildernessNothingPlaced) or nameof(GenerateViewModel.SpawnNothingPlaced)
            or nameof(GenerateViewModel.HasPlan) or nameof(GenerateViewModel.PlannedRoads) or nameof(LandToolController.HasPicture)
            or nameof(LandToolController.IsTracing))
            QueueTourUpdate();
    }

    private void QueueTourUpdate()
    {
        if (_tour is null || _tourUpdateQueued) return;
        _tourUpdateQueued = true;
        // Read the stage and Land state after the command finishes updating its view model.
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            _tourUpdateQueued = false;
            UpdateTour();
        });
    }

    private void UpdateTour()
    {
        if (_tour is null || _vm.IsBusy) return;
        var previous = _tour.Current;
        _tour.Update();
        if (_tour.Current != previous) ShowTourStep();
        else if (_tour.Tip is { } tip && tip != _shownTourTip)
        {
            ShowTourTip(tip);
            PositionTourTip();
        }
        else if (previous is { Target: TourTarget.TownSites or TourTarget.Highways or TourTarget.Trace } &&
                 FindTourTarget(previous.Target) != _lastDynamicTourTarget)
        {
            RevealTourTarget(previous);
            PositionTourTip();
        }
    }

    private void ShowTourStep()
    {
        if (_tour?.Current is not { } step)
        {
            EndTour();
            return;
        }

        int stage = TourStage(step.Target);
        if (stage > 0 && !_vm.IsLandMode && _world is not null)
        {
            _vm.ShowSidePanel = true;
            _vm.SidePanelTab = MainViewModel.GenerateTab;
            _vm.Generate.OpenStage = stage;
        }
        if (_tour.Tip is { } tip) ShowTourTip(tip);
        RevealTourTarget(step);
        PositionTourTip();
    }

    private void ShowTourTip(TourTipContent tip)
    {
        _shownTourTip = tip;
        TourTip.ShowStep(tip.Title, tip.Body, tip.CanGoBack);
    }

    private void RevealTourTarget(TourStep step)
    {
        if (step.Target is TourTarget.TownSites or TourTarget.Highways or TourTarget.Trace)
            _lastDynamicTourTarget = FindTourTarget(step.Target);
        if (step.Target is not (TourTarget.NewWorld or TourTarget.OpenWorld or TourTarget.ImportPicture or TourTarget.Trace)
            && TourStage(step.Target) == 0) return;
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (_tour?.Current == step && FindTourTarget(step.Target) is { IsVisible: true } target)
                target.BringIntoView();
        });
    }

    private static int TourStage(TourTarget target) => target switch
    {
        TourTarget.Terrain => 1,
        TourTarget.TownSites => 2,
        TourTarget.Features => 3,
        TourTarget.Highways => 4,
        TourTarget.Wilderness => 5,
        TourTarget.Spawns => 6,
        _ => 0,
    };

    private FrameworkElement TownsTourTarget() => _vm.Generate.HasPlan ? BuildTownsTarget : PlanTownsTarget;

    private FrameworkElement? FindTourTarget(TourTarget target) => target switch
    {
        TourTarget.NewWorld => NewWorldTarget,
        TourTarget.OpenWorld => OpenWorldTarget,
        TourTarget.Rectangle => RectangleTarget,
        TourTarget.SelectBoxes => SelectBoxesTarget,
        TourTarget.BuildWorld => BuildWorldTarget,
        TourTarget.LeaveLand => LeaveLandTarget,
        TourTarget.Terrain => GenerateTerrainTarget,
        TourTarget.TownSites => TownsTourTarget(),
        TourTarget.Features => GenerateFeaturesTarget,
        TourTarget.Highways => _vm.Generate.HasRoadPlan ? BuildRoadsTarget : GenerateHighwaysTarget,
        TourTarget.Wilderness => GenerateWildernessTarget,
        TourTarget.Spawns => GenerateSpawnsTarget,
        TourTarget.Raise => ToolTarget(TerrainGroup, EditorTool.Raise),
        TourTarget.Smooth => ToolTarget(TerrainGroup, EditorTool.Smooth),
        TourTarget.Town => ToolTarget(BuildGroup, EditorTool.Town),
        TourTarget.Road => ToolTarget(BuildGroup, EditorTool.Road),
        TourTarget.Validate => ValidateAction,
        TourTarget.Export => ExportAction,
        TourTarget.ImportPicture => ImportPictureTarget.IsVisible ? ImportPictureTarget
            : ReplaceLandPictureTarget.IsVisible ? ReplaceLandPictureTarget : null,
        TourTarget.Picture => PictureToolTarget,
        TourTarget.Trace => _landTools.IsTracing ? ApplyTraceTarget : TraceTarget,
        TourTarget.Brush => BrushTarget,
        TourTarget.Select => ToolTarget(NavigateGroup, EditorTool.Select),
        TourTarget.ReplacePrefab => ReplacePrefabTarget,
        _ => null,
    };

    private static FrameworkElement? ToolTarget(ListBox group, EditorTool tool) =>
        group.Items.OfType<ToolItem>().FirstOrDefault(item => item.Tool == tool) is { } item
            ? group.ItemContainerGenerator.ContainerFromItem(item) as FrameworkElement
            : null;

    private void PositionTourTip()
    {
        if (TourLayer.RenderSize.Width == 0 || TourLayer.RenderSize.Height == 0) return;
        var bounds = RootDock.TransformToVisual(TourLayer).TransformBounds(new Rect(RootDock.RenderSize));
        bounds.Intersect(new Rect(TourLayer.RenderSize));
        if (_showingTourOffer)
        {
            var anchor = _vm.IsLandMode ? (FrameworkElement)RectangleTarget : GenerateAction;
            TourTip.Place(bounds, VisibleTourTarget(anchor, bounds), TipSide.BelowOrAbove);
        }
        else if (_tour?.Current?.Target is { } key)
            TourTip.Place(bounds, VisibleTourTarget(FindTourTarget(key), bounds), key switch
            {
                TourTarget.NewWorld or TourTarget.OpenWorld => TipSide.Right,
                // The info card sits next to the side bar: keep the tip off the Prefabs tab the step asks for.
                TourTarget.ReplacePrefab => _vm.SideBarOnRight ? TipSide.Beside : TipSide.Right,
                TourTarget.ImportPicture or TourTarget.Trace => TipSide.Beside,
                _ when TourStage(key) > 0 => TipSide.Beside,
                _ => TipSide.BelowOrAbove,
            });
    }

    private Rect VisibleTourTarget(FrameworkElement? target, Rect bounds)
    {
        if (target is not { IsVisible: true } || target.RenderSize.Width == 0 || target.RenderSize.Height == 0
            || !RootDock.IsAncestorOf(target)) return Rect.Empty;

        var visible = target.TransformToVisual(TourLayer).TransformBounds(new Rect(target.RenderSize));
        visible.Intersect(bounds);
        for (DependencyObject? parent = target; parent is Visual visual && !visible.IsEmpty; parent = VisualTreeHelper.GetParent(parent))
        {
            if (VisualTreeHelper.GetClip(visual) is { } clip)
                visible.Intersect(visual.TransformToVisual(TourLayer).TransformBounds(clip.Bounds));
            if (visual == RootDock) break;
        }
        return visible.Width > 0 && visible.Height > 0 ? visible : Rect.Empty;
    }
}
