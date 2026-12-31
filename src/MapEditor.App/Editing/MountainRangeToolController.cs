using System.ComponentModel;
using System.Windows;
using MapEditor.App.Map;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Localization;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.App.Editing;

public sealed class MountainRangeToolController
{
    private readonly MapView _map;
    private readonly MainViewModel _vm;
    private readonly EditRunner _edits;
    private readonly List<(int X, int Z)> _outline = [];
    private readonly List<Point> _trace = [];
    private readonly object _worldReadLock = new();
    private World? _world;
    private CancellationTokenSource? _outlineCancellation;
    private Task<PreparedOutline?>? _preparedOutline;
    private CancellationTokenSource? _planning;
    private RangeWithTunnels? _preview;
    private bool _buildWhenReady;

    /// <summary>What stays the same while the options change.</summary>
    private sealed record PreparedOutline(MountainRange.ProtectedOutline Protection, MountainRangeTunnels Tunnels);

    public MountainRangeToolController(MapView map, MainViewModel vm, EditRunner edits)
    {
        (_map, _vm, _edits) = (map, vm, edits);
        map.ToolInput += OnToolInput;
        // Any edit stops a preview first: its worker reads the world the edit is about to change.
        edits.Started += (_, _) => { if (Cancel()) _vm.Status = "Range cancelled."; };
        vm.PropertyChanged += OnOptionChanged;
    }

    public Func<IReadOnlyList<StoredPrefabInfo>>? StoredPrefabs { get; init; }
    public Func<RoadPlan?>? CurrentRoadPlan { get; init; }

    /// <summary>The project's tunnels, and the bridges and generated roads that a new one must keep off.</summary>
    public required Func<(List<PlacedTunnel> Tunnels, List<PlacedBridge> Bridges, GeneratorSettings? Generator)> TunnelProject { get; init; }

    public World? World
    {
        get => _world;
        set
        {
            if (ReferenceEquals(_world, value)) return;
            Cancel();
            _world = value;
        }
    }

    public bool IsDragging { get; private set; }
    public bool HasRange => _outline.Count != 0;

    private bool CanBuild => _world is not null && (_planning is not null || _preview is not null);

    private void UpdateButtons() => (_vm.CanBuildMountainRange, _vm.CanCancelMountainRange) = (CanBuild, HasRange);

    private void OnToolInput(object? sender, ToolInputEventArgs e)
    {
        if (_world is not { } world || !_vm.IsMountainRangeTool) return;

        if (e.Phase == ToolPhase.Down)
        {
            if (_vm.IsBusy) return;
            if (HasRange)
            {
                _vm.Status = "Press Esc before you trace a new area.";
                return;
            }
            IsDragging = true;
        }
        if (!IsDragging) return;
        if (e.CaptureLost || (e.Phase == ToolPhase.Up && _vm.IsBusy))
        {
            Cancel(showStatus: true);
            return;
        }
        var point = (X: Math.Clamp((int)Math.Floor(e.MapPoint.X), 0, world.Size - 1),
            Z: Math.Clamp(world.Size - 1 - (int)Math.Floor(e.MapPoint.Y), 0, world.Size - 1));
        if (_outline.Count == 0 || point != _outline[^1])
        {
            _outline.Add(point);
            _trace.Add(new Point(point.X + 0.5, world.Size - point.Z - 0.5));
        }
        UpdateButtons();
        _map.ShowMountainRangeTrace(_trace, closed: e.Phase == ToolPhase.Up);
        if (e.Phase != ToolPhase.Up) return;

        IsDragging = false;
        if (_outline.Count < 3)
        {
            TooSmall();
            return;
        }
        _vm.Status = "Preparing the range preview.";
        _ = ReplanAsync();
    }

    private void OnOptionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!HasRange || IsDragging || _vm.IsBusy) return;
        if (e.PropertyName is nameof(MainViewModel.MountainRangeType) or nameof(MainViewModel.MountainRangeFoothills)
            or nameof(MainViewModel.MountainRangeHeight) or nameof(MainViewModel.MountainRangeSlopeWidth)
            or nameof(MainViewModel.MountainRangeRidgeSpacing) or nameof(MainViewModel.MountainRangeRoughness)
            or nameof(MainViewModel.MountainRangeCraggyPeaks) or nameof(MainViewModel.MountainRangeRoadSideSlope)
            or nameof(MainViewModel.MountainRangeSeed)
            || e.PropertyName == nameof(MainViewModel.MountainRangeRoads) && _vm.HasMountainRangeRoadChoice)
        {
            if (_buildWhenReady) _vm.Status = "Queued range build cancelled because the options changed.";
            _buildWhenReady = false;
            _ = ReplanAsync(debounce: true);
        }
    }

    private async Task ReplanAsync(bool debounce = false)
    {
        if (_world is not { } world || _vm.IsBusy) return;
        _planning?.Cancel();
        _preview = null;
        _map.ShowMountainRangePreview(null);
        using var request = new CancellationTokenSource();
        CancellationToken cancel = request.Token;
        _planning = request;
        UpdateButtons();
        try
        {
            if (debounce) await Task.Delay(60, cancel);
            var prepared = await (_preparedOutline ??= PrepareOutlineAsync(world)).WaitAsync(cancel);
            if (cancel.IsCancellationRequested || _vm.IsBusy) return;
            if (prepared is null)
            {
                TooSmall();
                return;
            }

            var settings = new MountainRangeSettings(_vm.MountainRangeType, _vm.MountainRangeFoothills, _vm.MountainRangeHeight,
                _vm.MountainRangeSlopeWidth, _vm.MountainRangeRidgeSpacing, _vm.MountainRangeRoughness, _vm.MountainRangeCraggyPeaks,
                _vm.MountainRangeSeed, _vm.MountainRangeRoadSideSlope);
            _vm.MountainRangeCrossesRoad = prepared.Tunnels.HasRoads;
            bool makeTunnels = _vm.HasMountainRangeRoadChoice && _vm.MountainRangeRoads == MountainRangeRoads.MakeTunnels;
            if (!makeTunnels) _vm.MountainRangeTunnelNote = "";
            var plan = CurrentRoadPlan?.Invoke();
            var (preview, outlines, coveredRoads) = await Task.Run(() =>
            {
                var delta = MountainRange.Plan(prepared.Protection.Outline, settings, cancel);
                lock (_worldReadLock)
                {
                    cancel.ThrowIfCancellationRequested();
                    var range = makeTunnels ? prepared.Tunnels.Plan(delta, cancel)
                        : RangeWithTunnels.WithGaps(MountainRange.Prepare(world, prepared.Protection, delta, cancel));
                    return (range, range.Tunnels.Select(t => new TunnelOutline(t)).ToArray(), range.Patch.CountCoveredRoads(world.Height, plan, cancel));
                }
            }, cancel);
            if (cancel.IsCancellationRequested || _vm.IsBusy) return;

            _planning = null;
            _preview = preview;
            _map.ShowMountainRangePreview(preview.Patch.HasChanges ? preview.Patch : null, outlines);
            if (makeTunnels)
            {
                string note = TunnelText.Range(preview);
                // Only when it changes: each step of a slider plans again.
                if (note != _vm.MountainRangeTunnelNote) _vm.Messages.Add(TunnelText.RangeMessage(preview));
                _vm.MountainRangeTunnelNote = note;
            }
            _vm.MountainRangeRoadWarning = ToolCardText.MountainRangeRoadWarning(coveredRoads);
            if (_buildWhenReady) Accept();
            else _vm.Status = "Press Enter to build the range or Esc to cancel.";
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (request.IsCancellationRequested) return;
            Cancel();
            App.LogError(ex);
            _vm.Status = "Could not show the range preview.";
        }
        finally
        {
            if (ReferenceEquals(_planning, request)) _planning = null;
            UpdateButtons();
        }
    }

    private Task<PreparedOutline?> PrepareOutlineAsync(World world)
    {
        _outlineCancellation = new CancellationTokenSource();
        CancellationToken cancel = _outlineCancellation.Token;
        var outline = _outline.ToArray();
        var library = _vm.Prefabs;
        var stored = StoredPrefabs?.Invoke()?.ToArray();
        var prefabs = world.ShownPrefabs.Select(p => p.Clone()).ToArray();
        var (tunnels, bridges, generator) = TunnelProject();
        PlacedTunnel[] standing = [.. tunnels.Select(t => t.Clone())];
        PlacedBridge[] stood = [.. bridges.Select(b => b.Clone())];
        var generated = generator is null ? null : GeneratorStages.RoadsOf(generator, highways: true);
        // The outline and protection have the lifetime of the trace, independent of option changes.
        return Task.Run(() =>
        {
            var measured = MountainRange.MeasureOutline(world.Size, outline, cancel);
            if (measured is null) return null;
            lock (_worldReadLock)
            {
                cancel.ThrowIfCancellationRequested();
                var protection = MountainRange.Protect(world, library, measured, stored, prefabs, cancel);
                var roads = CrossingRoads.Find(world, measured, cancel);
                return new PreparedOutline(protection, new(world, library, protection, roads, standing, stood, generated, prefabs));
            }
        }, cancel);
    }

    public void Reroll() => _vm.MountainRangeSeed = (int)Random.Shared.NextInt64(int.MinValue, (long)int.MaxValue + 1);

    public bool Accept()
    {
        if (_vm.IsBusy) return false;
        if (_planning is not null)
        {
            _buildWhenReady = true;
            return true;
        }
        if (_world is not { } world || _preview is not { } preview) return false;
        _buildWhenReady = false;
        Cancel();
        if (!preview.Patch.HasChanges)
            _vm.Status = "The range did not change the ground.";
        else if (_edits.Run(world, "Mountain range", session => preview.Apply(world, TunnelProject().Tunnels, session)))
            _vm.Status = preview.Tunnels.Count == 0 ? "Built the mountain range." : TunnelText.RangeBuilt(preview.Tunnels.Count);
        return true;
    }

    public bool Cancel(bool showStatus = false, bool announceQueued = true)
    {
        if (!HasRange) return false;
        _planning?.Cancel();
        _planning = null;
        _outlineCancellation?.Cancel();
        // A background edit can start as soon as the busy notification returns.
        // Drain world readers after cancellation. Geometry and shape work do not take this lock.
        lock (_worldReadLock)
        {
            _outlineCancellation?.Dispose();
        }
        _outlineCancellation = null;
        _preparedOutline = null;
        _preview = null;
        bool queued = _buildWhenReady;
        _buildWhenReady = false;
        IsDragging = false;
        _outline.Clear();
        _trace.Clear();
        _vm.MountainRangeRoadWarning = "";
        _vm.MountainRangeTunnelNote = "";
        _vm.MountainRangeCrossesRoad = false;
        UpdateButtons();
        _map.ShowMountainRangeTrace(null);
        _map.ShowMountainRangePreview(null);
        if (queued && announceQueued) _vm.Status = "Range cancelled. The queued build was cancelled.";
        else if (showStatus) _vm.Status = "Range cancelled.";
        return true;
    }

    private void TooSmall()
    {
        Cancel();
        _vm.Status = "Trace a larger area.";
    }
}
