using System.Windows;
using System.Windows.Input;
using MapEditor.App.Map;
using MapEditor.Core.Edit;
using MapEditor.Core.Generate;
using MapEditor.Core.Messages;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.App.Editing;

internal sealed class PoiGroupToolController
{
    private readonly MapView _map;
    private readonly MainViewModel _vm;
    private readonly EditRunner _edits;
    private readonly Func<IReadOnlyList<StoredPrefabInfo>> _stored;
    private readonly Func<BridgeOwners> _bridges;
    private readonly Func<List<WildernessPoi>?> _wilderness;
    private readonly Func<List<PlacedTunnel>>? _tunnels;
    private PoiGroupRow? _ready;
    private World? _world;
    private PoiGroupPlacer? _placer;
    private int _turn;
    private string? _status;
    private string? _previousStatus;
    private bool _placing;
    /// <summary>A group was just placed: the rest of that click, or a double click, must not reach its pieces.</summary>
    private bool _justPlaced;
    private readonly Action _deselect;

    public PoiGroupToolController(MapView map, MainViewModel vm, EditRunner edits,
        Func<IReadOnlyList<StoredPrefabInfo>> stored, Func<BridgeOwners> bridges, Func<List<WildernessPoi>?> wilderness, Action deselect,
        Func<List<PlacedTunnel>>? tunnels = null)
    {
        _deselect = deselect;
        _map = map;
        _vm = vm;
        _edits = edits;
        _stored = stored;
        _bridges = bridges;
        _wilderness = wilderness;
        _tunnels = tunnels;
        var previous = map.PreviewToolInput;
        map.PreviewToolInput = e => previous?.Invoke(e) == true || Input(e);
        map.CursorMoved += (_, point) => Refresh(point);
        map.ViewChanged += (_, _) => Refresh();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.SelectedGroup)) Pick();
            if (e.PropertyName == nameof(vm.IsBusy)) InvalidatePlan();
        };
    }

    public void SetWorld(World? world)
    {
        if (ReferenceEquals(_world, world)) return;
        Cancel();
        _world = world;
        _placer = null;
    }

    public bool Cancel()
    {
        if (_vm.SelectedGroup is null) return false;
        _vm.SelectedGroup = null;
        return true;
    }

    public bool Rotate(int turn)
    {
        if (_vm.SelectedGroup is null) return false;
        _turn = (_turn + turn) & 3;
        Refresh();
        return true;
    }

    private async void Pick()
    {
        _ready = null;
        _turn = 0;
        if (_vm.SelectedGroup is not { } row)
        {
            ClearPreview();
            return;
        }

        // Placing can replace the prefab selected on the map, and Delete or Page Up must not act on it meanwhile.
        _deselect();
        _ = ShowPicture(row);
        if (_world is not { } world) return;
        try
        {
            if (row.Group.Width <= world.Size && row.Group.Depth <= world.Size && row.Group.Width > 0 && row.Group.Depth > 0)
            {
                SetStatus($"Preparing {row.Name}...");
                await Task.Run(() => row.Group.Layout(0));
            }
            if (_vm.SelectedGroup != row || _world != world) return;
            _ready = row;
            Refresh();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            App.LogError(ex);
            if (_vm.SelectedGroup == row)
            {
                Cancel();
                _vm.Report($"Couldn't prepare {row.Name}. {ex.Message}", MessageKind.Error);
            }
        }
    }

    private async Task ShowPicture(PoiGroupRow row)
    {
        await row.LoadPreview();
        if (_vm.SelectedGroup == row && _map.GroupGhost is { } ghost)
            _map.GroupGhost = ghost with { Picture = row.Picture(_turn) };
    }

    public void Refresh() => Refresh(_map.IsMouseOver ? _map.ScreenToMap(Mouse.GetPosition(_map)) : null);

    public void InvalidatePlan()
    {
        _placer = null;
        if (_vm.SelectedGroup is null || _placing) return;
        _vm.GroupPlan = null;
        Refresh();
    }

    private void Refresh(Point? point)
    {
        if (_vm.IsBusy || _ready is not { } row || _vm.SelectedGroup != row || _world is not { } world)
        {
            _map.GroupGhost = null;
            _vm.GroupPlan = null;
            return;
        }
        if (point is not { } at)
        {
            ClearPreview();
            return;
        }

        var (x, z) = GridPoint(world, at);
        if (_vm.GroupPlan is { } previous && previous.Bounds.X0 + (previous.Bounds.X1 - previous.Bounds.X0) / 2 == x
            && previous.Bounds.Z0 + (previous.Bounds.Z1 - previous.Bounds.Z0) / 2 == z
            && _map.GroupGhost is { } ghost && ghost.Rotation == _turn)
            return;

        var plan = Placer(world).Plan(row.Group, x, z, _turn);
        _vm.GroupPlan = plan;
        _map.GroupGhost = plan.Bounds.IsEmpty ? null : new PrefabGhost(MapRect(world, plan.Bounds), -1, plan.Blocked is not null, Rotation: _turn)
        {
            Picture = row.Picture(_turn),
            Replaces = plan.Replaced.Values.Select(r => MapRect(world, r)).ToArray(),
        };
        SetStatus(plan.Blocked ?? $"{row.Name} · Click to place. Q/E turn it. Esc cancels.");
    }

    private void ClearPreview()
    {
        _map.GroupGhost = null;
        _vm.GroupPlan = null;
        if (_vm.Status == _status) _vm.ShowStatusHint(_previousStatus ?? "");
        _status = null;
        _previousStatus = null;
    }

    private void SetStatus(string text)
    {
        if (_vm.Status != _status) _previousStatus = _vm.Status;
        _vm.ShowStatusHint(_status = text);
    }

    private bool Input(ToolInputEventArgs input)
    {
        if (_justPlaced)
        {
            if (input.Phase != ToolPhase.Down || input.ClickCount > 1) return true;
            _justPlaced = false;
        }
        if (_vm.SelectedGroup is not { } row || _world is not { } world) return false;
        if (input.Phase != ToolPhase.Down) return true;
        if (_vm.IsBusy)
        {
            _vm.Status = "Wait for the current operation to finish.";
            return true;
        }
        if (_ready != row) return true;

        var (x, z) = GridPoint(world, input.MapPoint);
        var placer = Placer(world);
        var plan = placer.Plan(row.Group, x, z, _turn);
        if (plan.Blocked is { } reason)
        {
            Refresh(input.MapPoint);
            SetStatus(reason);
            return true;
        }
        PoiGroupPlacement? result = null;
        _placing = true;
        try
        {
            if (_edits.Run(world, $"Place {row.Name}", session =>
                {
                    result = placer.Place(row.Group, x, z, _turn, session, _wilderness());
                    if (session.HasChanges) _map.InvalidateRegion(session.Bounds);
                }) && result is not null)
            {
                _justPlaced = true;
                Cancel();
                _vm.Report($"Placed {row.Name}. {result.Placed.Count:N0} placed, {result.Replaced:N0} replaced, " +
                    $"{row.Group.MissingCount:N0} left out.", MessageKind.Normal);
            }
        }
        finally { _placing = false; }
        return true;
    }

    private PoiGroupPlacer Placer(World world) => _placer ??= new(world, _vm.Prefabs, _stored(), _bridges(), _wilderness(), _tunnels?.Invoke());

    private static (int X, int Z) GridPoint(World world, Point p) =>
        ((int)Math.Floor(p.X), world.Size - 1 - (int)Math.Floor(p.Y));

    private static Rect MapRect(World world, GridRect r) => new(r.X0, world.Size - r.Z1, r.X1 - r.X0, r.Z1 - r.Z0);
}
