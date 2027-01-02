using System.Windows;
using System.Windows.Input;
using MapEditor.App.Map;
using MapEditor.Core.Edit;
using MapEditor.Core.Generate;
using MapEditor.Core.GameData;
using MapEditor.Core.Localization;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.App.Editing;

/// <summary>
/// The Prefabs and Spawn points tools. With a prefab picked in the browser, clicks place it; otherwise clicks
/// select prefabs and drags move them. Spawn clicks add, select and drag spawns. Each change is one undo step.
/// </summary>
public sealed class PrefabToolController
{
    private readonly MapView _map;
    private readonly MainViewModel _vm;
    private readonly EditRunner _edits;

    private PrefabInstance? _selected;
    private SpawnPoint? _selectedSpawn;
    private PlacedTunnel? _selectedTunnel;
    private Point? _hover; // grid metres (x east, z north) under the mouse
    private Point? _pointerMap; // the same place in map pixels, for the spawn ghost
    private float _spawnRotation; // which way the next new spawn faces, degrees clockwise from north

    // Prefab drag: the prefab, where it was grabbed relative to its footprint centre, and where it would land.
    private PrefabInstance? _dragging;
    /// <summary>Quarter turns given with Q/E while dragging; they turn the ghost and are applied on the drop (one undo step).</summary>
    private int _dragTurns;
    private Point _groupStart;
    private PrefabGroup? _groupDrag;
    private string? _dragStatus;
    private string? _statusBeforeDrag;
    private EditSession? _groupEdit;
    private (int X, int Z) _groupDelta;
    /// <summary>Where the cursor last was in a drag, so Q/E can redraw the ghost without a mouse move.</summary>
    private Point _dragAt;
    private Vector _grab;
    private PrefabSpot? _dropSpot;
    private List<PrefabInstance> _dropCovered = []; // POIs the dragged one covers and replaces on drop
    private bool _dropInLot;

    // Spawn drag, moved live inside one undo step.
    private bool _spawnGrabbed;
    private EditSession? _spawnSession;

    public PrefabToolController(MapView map, MainViewModel vm, EditRunner edits)
    {
        _map = map;
        _vm = vm;
        _edits = edits;
        _map.ToolInput += OnToolInput;
        _map.CursorMoved += (_, m) =>
        {
            _pointerMap = m;
            if (_vm.IsLandMode) return;
            _hover = m is { } p && World is { } w ? new Point(p.X, w.Size - p.Y) : null;
            if (_dragging is null) UpdateGhost();
            UpdateSpawnGhost();
            // A hand over what the Select tool can pick up.
            if (_vm.IsSelectTool && !IsDragging && !_map.IsPanning)
            {
                var cursor = m is { } at && CanGrab(at) ? Cursors.Hand : null;
                if (_map.Cursor != cursor) _map.Cursor = cursor;
            }
        };
        _map.ViewChanged += (_, _) =>
        {
            if (_map.IsPanning) return;
            _pointerMap = _map.IsMouseOver ? _map.ScreenToMap(Mouse.GetPosition(_map)) : null;
            UpdateSpawnGhost();
        };
    }

    public World? World { get; set; }

    /// <summary>The prefab facts saved in the project, for a prefab the game folder no longer has.</summary>
    public Func<IReadOnlyList<StoredPrefabInfo>?>? StoredPrefabs { get; set; }

    private StoredPrefabInfo? StoredFor(PrefabInstance prefab) =>
        StoredPrefabs?.Invoke()?.FirstOrDefault(p => string.Equals(p.Name, prefab.Name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The project's bridges now. The Bridge tool's are picked whole; the Highways stage's can't be changed by hand.</summary>
    public Func<BridgeOwners>? Bridges { get; set; }

    /// <summary>The POIs of the world's towns now, to tell which are there more than once.</summary>
    public Func<TownPois>? TownPois { get; set; }

    internal List<WildernessPoi>? Wilderness => _vm.Generate.Settings.PlacedWilderness;

    /// <summary>The Bridge tool's bridge at a map point, including its ramps, for Select when there is no prefab there.</summary>
    public Func<Point, PlacedBridge?>? BridgeAt { get; set; }

    /// <summary>A click picked one of the Bridge tool's bridges: the whole bridge is wanted instead.</summary>
    public event EventHandler<PlacedBridge>? BridgePicked;
    public event EventHandler? PrefabMoved;
    public event EventHandler? PrefabReplaced;

    private const string StageBridgeNote =
        "This is part of a bridge the Highways stage built. Re-run or undo Highways to change it.";

    /// <summary>True (and says why) when <paramref name="p"/> is a stage bridge piece, which stays as the stage built it.</summary>
    private bool Locked(PrefabInstance? p)
    {
        if (p is null || Bridges?.Invoke().IsStagePiece(p) != true) return false;
        _vm.Status = StageBridgeNote;
        return true;
    }

    private bool Redirect(PrefabInstance? p)
    {
        if (p is null || Bridges?.Invoke().ToolOwner(p) is not { } bridge) return false;
        BridgePicked?.Invoke(this, bridge);
        return true;
    }

    private PrefabLibrary Library => _vm.Prefabs;


    public bool IsDragging => _dragging is not null || _spawnGrabbed;

    private bool Armed => _vm.PlacingPrefab is not null;

    private void OnToolInput(object? sender, ToolInputEventArgs e)
    {
        if (World is not { } world) return;
        if (e.CaptureLost && IsDragging)
        {
            Refresh();
            return;
        }
        if (_vm.IsBusy && e.Phase == ToolPhase.Down) return;
        var grid = new Point(e.MapPoint.X, world.Size - e.MapPoint.Y);
        if (_vm.IsPrefabTool) PrefabInput(world, e, grid);
        else if (_vm.SelectedTool == EditorTool.Spawn) SpawnInput(world, e, grid);
        else if (_vm.IsSelectTool) SelectInput(world, e, grid);
    }

    // ---- prefabs -----------------------------------------------------------

    private void PrefabInput(World world, ToolInputEventArgs e, Point grid)
    {
        switch (e.Phase)
        {
            case ToolPhase.Down when e.Modifiers.HasFlag(ModifierKeys.Shift):
                if (AnyAt(world, grid) is { } hit && !Redirect(hit))
                    Delete(world, hit);
                break;
            case ToolPhase.Down when Armed:
                Place(world, _vm.PlacingPrefab!);
                break;
            case ToolPhase.Down:
                SelectAndGrab(world, AnyAt(world, grid), grid);
                break;
            default:
                ContinuePrefabDrag(world, e, grid);
                break;
        }
    }

    /// <summary>What the Prefabs tool picks at a point: any prefab, also a part, but no piece of a tunnel.</summary>
    private PrefabInstance? AnyAt(World world, Point grid) =>
        WorldQuery.PrefabAt(world, world.GridToWorld((int)grid.X), world.GridToWorld((int)grid.Y), Library, tunnels: _vm.Tunnels);

    /// <summary>Selects a prefab and, if it is in the game folder, picks it up to be dragged.</summary>
    private void SelectAndGrab(World world, PrefabInstance? under, Point grid)
    {
        if (Redirect(under)) return;
        Select(under);
        if (Locked(under)) return; // selected to look at, but not picked up
        if (under?.Group is not null)
        {
            _dragging = under;
            _groupStart = _dragAt = grid;
            _dragTurns = 0;
            return;
        }
        if (under is null || Library.Find(under.Name) is not { } info) return;
        var (sx, sz) = info.Footprint(under.Rotation);
        var centre = new Point(world.WorldToGrid(under.Position.X) + sx / 2.0, world.WorldToGrid(under.Position.Z) + sz / 2.0);
        _dragging = under;
        _grab = grid - centre;
        _dragAt = grid;
        _dragTurns = 0;
        _dropSpot = null;
    }

    // ---- the Select tool ---------------------------------------------------

    public bool HasSpawnSelected => _selectedSpawn is not null;

    internal PrefabInstance? SelectedPrefab => _selectedSpawn is null ? _selected : null;
    internal SpawnPoint? SelectedSpawn => _selectedSpawn;

    internal void SelectPasted(PrefabInstance? prefab, SpawnPoint? spawn)
    {
        SelectSpawn(null);
        Select(prefab);
        if (spawn is not null) SelectSpawn(spawn);
    }

    /// <summary>What the Select tool picks at a point: POIs, traders and street tiles (the smallest under it), not parts.</summary>
    private PrefabInstance? PickAt(World world, Point grid) =>
        WorldQuery.PrefabAt(world, world.GridToWorld((int)grid.X), world.GridToWorld((int)grid.Y), Library,
            info => info is not { IsPart: true }, includeGroupParts: true, _vm.Tunnels);

    private TunnelOutline? TunnelAt(Point grid) => _vm.Tunnels.HitTest(new((float)grid.X, (float)grid.Y), _map.Scale);

    /// <summary>
    /// Whether the Select tool needs a press at a map point that picks nothing up: it selects a tunnel, or takes away the
    /// selection of one.
    /// </summary>
    public bool TakesPress(Point mapPoint) =>
        World is not null && (_selectedTunnel is not null || IsTunnelAt(mapPoint));

    public bool IsTunnelAt(Point mapPoint) => World is { } world && TunnelAt(new Point(mapPoint.X, world.Size - mapPoint.Y)) is not null;

    private SpawnPoint? SpawnNear(World world, Point grid) =>
        SpawnHelper.Near(world, (float)grid.X, (float)grid.Y, (float)Math.Max(4, 8 / _map.Scale));

    /// <summary>Whether the Select tool would pick something up at a map point.</summary>
    public bool CanGrab(Point mapPoint)
    {
        if (World is not { } world) return false;
        var grid = new Point(mapPoint.X, world.Size - mapPoint.Y);
        return SpawnNear(world, grid) is not null || PickAt(world, grid) is not null || BridgeAt?.Invoke(mapPoint) is not null;
    }

    /// <summary>The Select tool: a press selects a spawn point, prefab or tunnel, or passes a bridge to the Bridge tool.</summary>
    private void SelectInput(World world, ToolInputEventArgs e, Point grid)
    {
        switch (e.Phase)
        {
            case ToolPhase.Down when SpawnNear(world, grid) is { } spawn:
                Select(null);
                SelectSpawn(spawn);
                _spawnGrabbed = true;
                break;
            case ToolPhase.Down:
                SelectSpawn(null);
                var prefab = PickAt(world, grid);
                if (prefab is null && BridgeAt?.Invoke(e.MapPoint) is { } bridge)
                    BridgePicked?.Invoke(this, bridge);
                else
                {
                    SelectAndGrab(world, prefab, grid);
                    if (prefab is null) SelectTunnel(TunnelAt(grid));
                }
                break;
            case ToolPhase.Move when _spawnGrabbed && e.DragThresholdPassed:
                DragSpawn(world, grid);
                break;
            case ToolPhase.Up when _spawnGrabbed:
                EndSpawnDrag();
                break;
            default:
                ContinuePrefabDrag(world, e, grid);
                break;
        }
    }

    private void ContinuePrefabDrag(World world, ToolInputEventArgs e, Point grid)
    {
        switch (e.Phase)
        {
            case ToolPhase.Move when _dragging is not null && e.DragThresholdPassed:
                DragTo(world, grid);
                break;
            case ToolPhase.Up when _dragging is not null:
                EndDrag(world);
                break;
        }
    }

    private void Place(World world, PrefabInfo info)
    {
        if (_hover is not { } at) return;
        var spot = PrefabPlacer.SpotAt(world, Library, info, (float)at.X, (float)at.Y, _vm.PrefabRotation, out var lot,
            snapTiles: Snaps, lotTurns: PickLotTurns(info), snapLots: Snaps);
        spot = Snapped(world, info, spot, lot, null);
        bool inLot = lot is { Fits: true };
        var covered = PrefabPlacer.Covered(world, Library, info, spot);
        var tunnels = TunnelProject?.Invoke().Tunnels;
        if (PrefabPlacer.Blocked(world, Library, info, spot, covered, Bridges?.Invoke(), tunnels: tunnels, flatten: _vm.PrefabFlatten && !inLot) is { } blocked)
        {
            _vm.Status = blocked;
            return;
        }
        var problems = PrefabPlacer.Check(world, Library, info, spot, covered, snappedToLot: inLot, tunnels, _vm.PrefabFlatten);
        PrefabInstance placed = null!;
        int parts = 0;
        if (!Run(world, "Place " + info.Name, session =>
            {
                foreach (var old in covered) PrefabPlacer.Delete(world, Library, old, session);
                placed = PrefabPlacer.Place(world, info, spot, _vm.PrefabFlatten, session, inLot, Library, tunnels);
                parts = AddParts(world, info, spot, inLot ? lot!.Tile : null);
            }))
            return;
        Select(placed);
        _vm.Status = $"Placed {info.Name} at {Where(spot)}"
            + (inLot ? $", in a {lot!.Lot.Size.X}×{lot.Lot.Size.Z} m lot" : "")
            + (parts > 0 ? $", with {parts} parts" : "")
            + Replacing(covered)
            + (problems.Count > 0 ? ". Warning: " + string.Join(", ", problems) : ".");
        UpdateGhost();
    }

    /// <summary>Adds the parts from the prefab's markers if asked; returns how many.</summary>
    private int AddParts(World world, PrefabInfo info, PrefabSpot spot, PrefabInstance? lotTile)
    {
        if (!_vm.PrefabAddParts) return 0;
        // RWG filters tagged part markers by the district: the lot's tile, the tile itself, or the wilderness.
        string? district = lotTile is not null ? Library.Find(lotTile.Name)?.District : info.IsStreetTile ? info.District : "wilderness";
        var parts = PrefabPlacer.MarkerParts(Library, info, spot, Environment.TickCount, district);
        world.Prefabs.AddRange(parts);
        return parts.Count;
    }

    /// <summary>
    /// The card's Replace…: the next pick in the browser becomes the replacement for the selected prefab, instead of a
    /// prefab to place (#386). The browser's current pick is dropped, so it can't count as the replacement.
    /// </summary>
    public void StartReplace()
    {
        if (_selected is not { } old || Locked(old) || _vm.IsTraderTool) return;
        _vm.SelectedGroup = null;
        _vm.SelectedPrefabInfo = null;
        _vm.PickingReplacement = true;
        _vm.Status = $"Pick the replacement for {old.Name} in the Prefabs tab.";
    }

    /// <summary>Swaps the selected prefab for the one picked in the browser, in the same place and facing.</summary>
    public void ReplaceSelected()
    {
        if (World is not { } world || _selected is not { } old || Locked(old)) return;
        if (_vm.SelectedPrefabInfo is not { } info)
        {
            _vm.Status = "Pick the replacement in the prefab list first.";
            return;
        }
        var oldInfo = Library.Find(old.Name);
        var stored = StoredFor(old);
        if (info.IsStreetTile != (oldInfo?.IsStreetTile ?? stored?.IsStreetTile ?? false))
        {
            _vm.Status = "Street tiles can only be swapped for street tiles, and POIs for POIs.";
            return;
        }
        var bridges = Bridges?.Invoke();
        var tunnels = TunnelProject?.Invoke().Tunnels;
        var plan = PrefabPlacer.PlanReplace(world, Library, old, info, bridges, stored, tunnels, _vm.PrefabFlatten);
        if (plan.Blocked is { } blocked)
        {
            _vm.Status = blocked;
            return;
        }
        PrefabInstance placed = null!;
        if (!Run(world, $"Replace {old.Name}", session =>
            {
                var (p, lot) = PrefabPlacer.Replace(world, Library, old, info, _vm.PrefabFlatten, session, stored, bridges, tunnels);
                placed = p;
                AddParts(world, info, new PrefabSpot(p.Position.X, p.Position.Y, p.Position.Z, p.Rotation), lot?.Tile);
            }, PrefabReplaced))
            return;
        Select(placed);
        // Stop placing, so the next click selects instead of dropping another copy.
        _vm.SelectedPrefabInfo = null;
        _vm.Status = plan.Done;
    }

    /// <summary>
    /// Page Up and Page Down: raises or lowers the selected prefab (and what is on it) by whole blocks. They do nothing
    /// while the mouse button is down on it, as in Multi-select: the drop puts it on the ground under the pointer (#355).
    /// </summary>
    public void NudgeHeight(int blocks)
    {
        if (IsDragging || World is not { } world || _selected is not { } p) return;
        if (p.Group is { } group)
        {
            EditGroup(world, p, (blocks > 0 ? "Raise " : "Lower ") + group.Name, (group, session) => group.NudgeHeight(blocks, session));
            return;
        }
        if (Library.Find(p.Name) is null) return;
        if (Locked(p)) return;
        var spot = new PrefabSpot(p.Position.X, p.Position.Y + blocks, p.Position.Z, p.Rotation);
        // The ground stays as it is; the game copies the prefab's own terrain in on load.
        if (!Run(world, blocks > 0 ? $"Raise {p.Name}" : $"Lower {p.Name}",
                session => PrefabPlacer.Move(world, Library, p, spot, flatten: false, session)))
            return;
        Select(p);
        _vm.Status = $"{p.Name} is now at y {p.Position.Y}.";
    }

    private void DragTo(World world, Point grid)
    {
        var p = _dragging!;
        if (p.Group is { } group)
        {
            _groupDrag ??= CaptureGroup(world, p);
            _groupEdit ??= _edits.Begin(world, "Move " + group.Name);
            _dragAt = grid;
            _groupDelta = ((int)Math.Round(grid.X - _groupStart.X), (int)Math.Round(grid.Y - _groupStart.Y));
            var preview = _groupDrag.Preview(_groupDelta.X, _groupDelta.Z, _dragTurns, flatten: _vm.PrefabFlatten);
            _map.HiddenPrefabs = _groupDrag.MovingPrefabs;
            ShowGroup(world, preview.Layout, preview.Replaced.Values);
            ShowDragStatus(preview.Problem ?? $"Moving {group.Name}.");
            return;
        }
        if (Library.Find(p.Name) is not { } info) return;
        _dragAt = grid;
        var centre = grid - _grab;
        var ignore = PrefabPlacer.Contents(world, Library, p);
        ignore.Add(p);
        // Only the ghost shows while dragging: the prefab and what stands on it leave their old place.
        _map.HiddenPrefabs ??= new HashSet<PrefabInstance>(ignore, ReferenceEqualityComparer.Instance);
        // A POI turned in its lot keeps that turn from the street in the lot it's dragged to (#42), plus any Q/E
        // turns given while dragging. If it doesn't fit there turned, it faces the street instead.
        var spot = PrefabPlacer.SpotAt(world, Library, info, (float)centre.X, (float)centre.Y, p.Rotation + _dragTurns, out var lot, ignore,
            snapTiles: Snaps, lotTurns: LotTurnsOf(world, p, info, ignore).Turns + _dragTurns, faceStreetIfTurnedDoesNotFit: true,
            snapLots: Snaps);
        spot = Snapped(world, info, spot, lot, ignore);
        _dropInLot = lot is { Fits: true };
        _dropSpot = spot;
        _dropCovered = PrefabPlacer.Covered(world, Library, info, spot, ignore);
        var problems = PrefabPlacer.Check(world, Library, info, spot, [.. ignore, .. _dropCovered], _dropInLot, TunnelProject?.Invoke().Tunnels,
            _vm.PrefabFlatten, PrefabPlacer.Footprint(world, p, Library));
        ShowGhost(info, spot, problems, lot, _dropCovered, [.. ignore, .. _dropCovered]);
    }

    private void EndDrag(World world)
    {
        var p = _dragging!;
        if (p.Group is not null)
        {
            var drag = _groupDrag;
            var edit = _groupEdit;
            var (dx, dz) = _groupDelta;
            int turns = _dragTurns;
            DropDrag();
            string? problem = null;
            if (drag is not null && edit is not null &&
                _edits.Step(edit, s => problem = drag.Apply(dx, dz, turns, _vm.PrefabFlatten, replaceCovered: true, s)))
            {
                if (problem is not null) _vm.Status = problem;
                else if (Commit(edit))
                {
                    PrefabMoved?.Invoke(this, EventArgs.Empty);
                    if (drag.DescribeMove(p.Group!.Name) is { } text) _vm.Status = text;
                }
            }
            Select(world.Prefabs.Contains(p) ? p : null);
            return;
        }
        _dragging = null;
        _dragTurns = 0;
        ClearGhost();
        _map.HiddenPrefabs = null;
        if (_dropSpot is not { } spot || spot.Position == p.Position && spot.Rotation == p.Rotation)
        {
            Select(p);
            return;
        }
        if (Library.Find(p.Name) is { } info
            && PrefabPlacer.Blocked(world, Library, info, spot, _dropCovered, Bridges?.Invoke(),
                [.. PrefabPlacer.Contents(world, Library, p), p], TunnelProject?.Invoke().Tunnels, _vm.PrefabFlatten && !_dropInLot,
                PrefabPlacer.Footprint(world, p, Library)) is { } blocked)
        {
            _dropCovered = [];
            Select(p);
            _vm.Status = blocked;
            return;
        }
        var moved = _vm.IsSelectTool && spot.Position != p.Position ? PrefabMoved : null;
        MoveTo(world, p, spot, _dropInLot, "Move " + p.Name, _dropCovered, moved);
        _dropCovered = [];
    }

    private void MoveTo(World world, PrefabInstance p, PrefabSpot spot, bool inLot, string label,
        List<PrefabInstance>? covered = null, EventHandler? onCommitted = null)
    {
        if (Locked(p)) return;
        if (!Run(world, label, session =>
            {
                foreach (var old in covered ?? []) PrefabPlacer.Delete(world, Library, old, session);
                PrefabPlacer.Move(world, Library, p, spot, _vm.PrefabFlatten, session, inLot, TunnelProject?.Invoke().Tunnels);
            }, onCommitted))
            return;
        Select(p);
        _vm.Status = $"Moved {p.Name} to {Where(spot)}{Replacing(covered ?? [])}.";
    }

    /// <summary>How near (in screen pixels) a POI's edge must come to a street tile's edge to snap to it.</summary>
    private const double EdgeSnapPixels = 10;

    /// <summary>
    /// The quarter turns from facing the street that the browser's pick gets in a lot: Q/E from where it started (#37).
    /// A new pick starts at <see cref="PrefabInfo.RotationToFaceNorth"/>, so it faces the street until it is turned.
    /// </summary>
    private int PickLotTurns(PrefabInfo info) => (_vm.PrefabRotation - info.RotationToFaceNorth) & 3;

    /// <summary>How many quarter turns a placed prefab is from facing the street of the lot it stands in, and whether it is in one.</summary>
    private (int Turns, bool InLot) LotTurnsOf(World world, PrefabInstance p, PrefabInfo info, IReadOnlyCollection<PrefabInstance> ignore)
    {
        if (info.IsPart || info.IsStreetTile) return (0, false);
        var (sx, sz) = info.Footprint(p.Rotation);
        float cx = world.WorldToGrid(p.Position.X) + sx / 2f, cz = world.WorldToGrid(p.Position.Z) + sz / 2f;
        if (PrefabPlacer.FindLot(world, Library, info, cx, cz, ignore) is not { } lot) return (0, false);
        var parent = new PrefabSpot(lot.Tile.Position.X, lot.Tile.Position.Y, lot.Tile.Position.Z, lot.Tile.Rotation);
        int turns = (p.Rotation - PrefabPlacer.LotSpot(parent, lot.Lot, info).Rotation) & 3;
        // Raised or lowered with PgUp/PgDn it is still in the lot, so only x and z count.
        var spot = PrefabPlacer.LotSpot(parent, lot.Lot, info, turns);
        return (turns, spot.X == p.Position.X && spot.Z == p.Position.Z);
    }

    /// <summary>
    /// A POI's spot with its edges snapped to street tiles nearby, unless it sits in a street-tile lot (which places it) or
    /// Alt is held.
    /// </summary>
    private PrefabSpot Snapped(World world, PrefabInfo info, PrefabSpot spot, LotSnap? lot, IReadOnlyCollection<PrefabInstance>? ignore)
    {
        if (lot is { Fits: true } || !Snaps) return spot;
        int snap = (int)Math.Clamp(Math.Round(EdgeSnapPixels / _map.Scale), 1, 20);
        return PrefabPlacer.SnapToTiles(world, Library, info, spot, snap, ignore);
    }

    /// <summary>
    /// Street tiles snap to the grid of a tile nearby, and POIs into lots and to tile edges, unless Alt is held (#60).
    /// </summary>
    private static bool Snaps => !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);

    private static string Replacing(List<PrefabInstance> covered, string lead = ", ") =>
        covered.Count == 0 ? "" : lead + "replacing " + string.Join(", ", covered.Select(p => p.Name));

    private void Delete(World world, PrefabInstance p)
    {
        if (Locked(p)) return;
        if (p.Group is { } group)
        {
            EditGroup(world, p, "Delete " + group.Name, (selection, session) => selection.Delete(session), $"Deleted {group.Name}.");
            UpdateGhost();
            return;
        }
        int removed = 0;
        if (!Run(world, "Delete " + p.Name, session => removed = PrefabPlacer.Delete(world, Library, p, session, StoredFor(p)))) return;
        if (ReferenceEquals(_selected, p) || !world.ShownPrefabs.Contains(_selected!)) Select(null);
        else Select(_selected); // Its card can have counted this one.
        _vm.Status = removed > 1 ? $"Deleted {p.Name} and the {removed - 1} prefabs on it." : $"Deleted {p.Name}.";
        UpdateGhost(); // The POI to place can have been told of this one.
    }

    /// <summary>Q and E: turn the prefab being placed, or the selected one, a quarter turn (Q counter-clockwise).</summary>
    public void Rotate(int quarterTurns)
    {
        if (World is not { } world) return;
        if (Armed)
        {
            _vm.PrefabRotation = (_vm.PrefabRotation + quarterTurns) & 3;
            UpdateGhost();
            return;
        }
        // While dragging, Q/E turns the prefab under the cursor; the turn is made on the drop.
        if (_dragging is not null)
        {
            _dragTurns = (_dragTurns + quarterTurns) & 3;
            if (_dropSpot is not null || _dragging.Group is not null) DragTo(world, _dragAt);
            return;
        }
        if (Locked(_selected)) return;
        if (_selected is { Group: { } group } member)
        {
            EditGroup(world, member, "Rotate " + group.Name,
                (selection, session) => selection.Apply(0, 0, quarterTurns, _vm.PrefabFlatten, replaceCovered: false, session), $"Turned {group.Name}.");
            return;
        }
        if (_selected is not { } p || Library.Find(p.Name) is not { } info)
        {
            if (_selected is not null) _vm.Status = $"{_selected.Name} is not in the game folder's prefabs, so it can't be turned.";
            return;
        }
        // Turn about the footprint centre; street tiles are square and stay where they are.
        var (sx, sz) = info.Footprint(p.Rotation);
        var centre = new Point(world.WorldToGrid(p.Position.X) + sx / 2.0, world.WorldToGrid(p.Position.Z) + sz / 2.0);
        var ignore = PrefabPlacer.Contents(world, Library, p);
        ignore.Add(p);
        // In a lot it turns in place, still against the street side (#37).
        var (turns, inLot) = LotTurnsOf(world, p, info, ignore);
        var spot = PrefabPlacer.SpotAt(world, Library, info, (float)centre.X, (float)centre.Y, p.Rotation + quarterTurns, out var lot, ignore,
            snapTiles: false, lotTurns: turns + quarterTurns);
        if (inLot && lot is not { Fits: true })
        {
            _vm.Status = lot is null ? $"{p.Name} can't turn that way in its lot."
                : $"Turned that way, {p.Name} doesn't fit its {lot.Lot.Size.X}×{lot.Lot.Size.Z} m lot.";
            return;
        }
        if (PrefabPlacer.TunnelBlocked(world, info, spot, TunnelProject?.Invoke().Tunnels, _vm.PrefabFlatten && !inLot,
                PrefabPlacer.Footprint(world, p, Library)) is { } blocked)
        {
            _vm.Status = blocked;
            return;
        }
        MoveTo(world, p, spot, lot is { Fits: true }, "Rotate " + p.Name);
    }

    /// <summary>
    /// Delete key: removes the selected prefab or spawn. A drag under way is dropped first, so the item is deleted where
    /// it was before the drag (a prefab's move doesn't change the ground at the drop place), and a lost drag can't bring
    /// the deleted item back (#323).
    /// </summary>
    public void DeleteSelected()
    {
        if (World is not { } world) return;
        if (_selectedTunnel is not null)
        {
            DeleteTunnel(world);
            return;
        }
        if (_dragging is not null) DropDrag();
        else if (_spawnGrabbed) DropSpawnDrag(world);
        if ((_vm.SelectedTool == EditorTool.Spawn || _vm.IsSelectTool) && _selectedSpawn is { } spawn)
        {
            if (!Run(world, "Delete spawn", session => SpawnHelper.Delete(world, spawn, session))) return;
            SelectSpawn(null);
            UpdateSpawnGhost();
            _vm.Status = "Deleted the spawn point.";
        }
        else if ((_vm.IsPrefabTool || _vm.IsSelectTool) && _selected is { } p)
        {
            Delete(world, p);
        }
    }

    /// <summary>The project's tunnels, with what can stand on their ground.</summary>
    public Func<(List<PlacedTunnel> Tunnels, List<PlacedBridge> Bridges, GeneratorSettings? Generator)>? TunnelProject { get; set; }

    /// <summary>Asks what a deleted tunnel becomes: true for an open cutting, false for solid ground, null to keep it.</summary>
    public Func<TunnelOpenProblem?, bool?>? AskDeleteTunnel { get; set; }

    private void DeleteTunnel(World world)
    {
        if (_vm.IsBusy || TunnelProject is null) return;
        var (tunnels, bridges, generator) = TunnelProject();
        if (_selectedTunnel is not { } tunnel || !tunnels.Contains(tunnel)) return;
        var stored = StoredPrefabs?.Invoke();
        var problem = TunnelTakeDown.WhyNotOpen(world, Library, tunnels, tunnel, bridges, generator, stored);
        if (AskDeleteTunnel?.Invoke(problem) is not { } open) return;
        // The window ran on behind the question.
        if (_vm.IsBusy || !ReferenceEquals(world, World) || !ReferenceEquals(tunnel, _selectedTunnel) || !tunnels.Contains(tunnel)) return;
        if (!Run(world, TunnelText.Delete, session =>
            {
                if (open) TunnelTakeDown.RemoveToOpenCutting(world, Library, tunnels, tunnel, session, bridges, generator, stored);
                else TunnelTakeDown.RemoveToSolidGround(world, Library, tunnels, tunnel, session, bridges, generator);
            })) return;
        SelectTunnel(null);
        _vm.Status = TunnelText.Deleted(open);
    }

    /// <summary>Selects a prefab picked in the Placed list.</summary>
    public void SelectPlaced(PrefabInstance p)
    {
        if (World is not { } world || !world.ShownPrefabs.Contains(p) || _vm.Tunnels.Owns(p)) return;
        if (Redirect(p)) return;
        _vm.SelectedGroup = null;
        SelectSpawn(null);
        Select(p);
    }

    public void Deselect()
    {
        Select(null);
        SelectSpawn(null);
        SelectTunnel(null);
    }

    /// <summary>Finishes an active drag as if the mouse button was released.</summary>
    internal bool FinishDrag()
    {
        if (_spawnGrabbed) EndSpawnDrag();
        else if (_dragging is not null && World is { } world) EndDrag(world);
        else return false;
        return true;
    }

    /// <summary>Status bar text for a group drag. It changes on every mouse move, so it stays out of the Messages panel (#800).</summary>
    private void ShowDragStatus(string text)
    {
        if (_dragStatus is null || _vm.Status != _dragStatus) _statusBeforeDrag = _vm.Status;
        _vm.ShowStatusHint(_dragStatus = text);
    }

    private void ClearDragStatus()
    {
        if (_dragStatus is not null && _vm.Status == _dragStatus) _vm.ShowStatusHint(_statusBeforeDrag ?? "");
        _dragStatus = null;
        _statusBeforeDrag = null;
    }

    /// <summary>Ends a prefab drag without the move: the prefab stays where it was.</summary>
    private void DropDrag()
    {
        ClearDragStatus();
        _dragging = null;
        _groupDrag = null;
        _groupEdit = null;
        _dragTurns = 0;
        _dropSpot = null;
        _dropCovered = [];
        ClearGhost();
        _map.HiddenPrefabs = null;
    }

    /// <summary>Esc: finishes a drag, ends the wait for a replacement, stops placing, or clears the selection.</summary>
    public bool Cancel()
    {
        if (_dragging is { Group: not null } groupMember)
        {
            DropDrag();
            Select(groupMember);
            return true;
        }
        if (FinishDrag()) return true;
        // The card waits for a replacement or shows one: drop the pick, back to the map prefab.
        if (_vm.PickingReplacement && _selected is not null && !_vm.IsTraderTool)
        {
            _vm.EndReplacement();
            return true;
        }
        if (_vm.SelectedTool == EditorTool.Prefab && Armed)
        {
            _vm.SelectedPrefabInfo = null;
            return true;
        }
        if (_selected is null && _selectedSpawn is null && _selectedTunnel is null) return false;
        Select(null);
        SelectSpawn(null);
        SelectTunnel(null);
        return true;
    }

    // ---- spawns ------------------------------------------------------------

    private void SpawnInput(World world, ToolInputEventArgs e, Point grid)
    {
        _pointerMap = e.MapPoint;
        switch (e.Phase)
        {
            case ToolPhase.Down:
                var near = SpawnNear(world, grid);
                if (e.Modifiers.HasFlag(ModifierKeys.Shift))
                {
                    if (near is null) return;
                    _selectedSpawn = near;
                    DeleteSelected();
                    return;
                }
                if (!InsideWorld(world, grid)) return;
                if (near is not null)
                {
                    SelectSpawn(near);
                    _spawnGrabbed = true;
                    UpdateSpawnGhost();
                    return;
                }
                SpawnPoint spawn = null!;
                if (!Run(world, "Add spawn", session =>
                    spawn = SpawnHelper.Add(world, (int)grid.X, (int)grid.Y, _spawnRotation, session))) return;
                SelectSpawn(spawn);
                UpdateSpawnGhost();
                _vm.Status = $"Added a spawn point; the world has {world.Spawns.Count}. RWG makes 12.";
                break;
            case ToolPhase.Move when _spawnGrabbed && e.DragThresholdPassed:
                DragSpawn(world, grid);
                break;
            case ToolPhase.Up when _spawnGrabbed:
                EndSpawnDrag();
                break;
        }
    }

    private void DragSpawn(World world, Point grid)
    {
        if (_selectedSpawn is not { } moving || !world.Height.Contains((int)grid.X, (int)grid.Y)) return;
        _spawnSession ??= _edits.Begin(world, "Move spawn");
        if (_edits.Step(_spawnSession, s => SpawnHelper.Move(world, moving, (int)grid.X, (int)grid.Y, s)))
            SelectSpawn(moving);
        else
        {
            _spawnGrabbed = false;
            _spawnSession = null;
        }
    }

    private void EndSpawnDrag()
    {
        _spawnGrabbed = false;
        if (_spawnSession is { } session)
        {
            _spawnSession = null;
            Commit(session);
        }
        UpdateSpawnGhost();
    }

    /// <summary>Ends a spawn drag without the move: the spawn goes back where it was and stays selected.</summary>
    private void DropSpawnDrag(World world)
    {
        _spawnGrabbed = false;
        if (_spawnSession is { } session)
        {
            _spawnSession = null;
            // The rollback puts back copies of the spawns in the same order, so the selection moves to the copy.
            int index = _selectedSpawn is { } spawn ? world.Spawns.IndexOf(spawn) : -1;
            session.Rollback();
            _map.InvalidateRegion(session.Bounds);
            SelectSpawn(index >= 0 && index < world.Spawns.Count ? world.Spawns[index] : null);
        }
        UpdateSpawnGhost();
    }

    /// <summary>
    /// Q and E: turn the spawn about to be placed, else the selected one, 45 degrees (Q counter-clockwise). While one is
    /// dragged, the turn is part of the move, so a lost drag drops both (#323).
    /// </summary>
    public void RotateSpawn(float degrees)
    {
        if (_vm.IsSpawnTool && !_vm.IsLandMode && _map.SpawnGhost is { } ghost)
        {
            _spawnRotation = SpawnHelper.WrapRotation(_spawnRotation + degrees);
            _map.SpawnGhost = (ghost.MapPoint, _spawnRotation);
            return;
        }
        if (World is not { } world || _selectedSpawn is not { } spawn) return;
        if (_spawnGrabbed)
        {
            _spawnSession ??= _edits.Begin(world, "Move spawn");
            if (_edits.Step(_spawnSession, s => SpawnHelper.Rotate(world, spawn, degrees, s)))
                SelectSpawn(spawn);
            else
            {
                _spawnGrabbed = false;
                _spawnSession = null;
            }
            return;
        }
        if (!Run(world, "Rotate spawn", session => SpawnHelper.Rotate(world, spawn, degrees, session))) return;
        SelectSpawn(spawn);
    }

    // ---- selection and display ----------------------------------------------

    public void Ungroup()
    {
        if (IsDragging || World is not { } world || _selected is not { Group: { } group } member) return;
        if (Run(world, "Ungroup " + group.Name, CaptureGroup(world, member).Ungroup))
        {
            Select(member);
            _vm.Status = $"Ungrouped {group.Name}.";
        }
    }

    private IReadOnlyList<MissingPoi> MissingIn(PlacedPoiGroup group, IEnumerable<PrefabInstance> members) =>
        MissingGroupPieces.Find(group, members, Library, _vm.GeneratorPrefabs, StoredPrefabs?.Invoke());

    /// <summary>Deletes the selected group's pieces that are not in the game folder. The group stays selected.</summary>
    public void RemoveMissing()
    {
        if (IsDragging || World is not { } world || _selected?.Group is not { } group) return;
        EditMissing(world, "Remove missing pieces", session => MissingGroupPieces.Remove(world, Library, group, StoredPrefabs?.Invoke(), session),
            (count, name) => $"Removed {count:N0} missing {(count == 1 ? "piece" : "pieces")} from {name}.");
    }

    /// <summary>The selected group and the rows for the Replace missing prefabs dialog, or null if nothing is missing.</summary>
    public (PlacedPoiGroup Group, IReadOnlyList<MissingPieceRow> Rows)? MissingRows()
    {
        if (IsDragging || World is not { } world || _selected?.Group is not { } group) return null;
        var missing = MissingIn(group, world.Prefabs.Where(p => p.Group == group));
        return missing.Count == 0 ? null : (group, MissingGroupPieces.Rows(missing, _vm.GeneratorPrefabs));
    }

    /// <summary>Replaces the selected group's missing prefabs as picked in the dialog. The group stays selected.</summary>
    public void ReplaceMissing(PlacedPoiGroup group, IReadOnlyList<MissingPoi> picked)
    {
        // Game Link can change the world or the selection while the dialog is open.
        if (IsDragging || World is not { } world || _selected?.Group != group) return;
        EditMissing(world, "Replace missing prefabs", session => MissingGroupPieces.Replace(world, Library, group, picked, StoredPrefabs?.Invoke(), session),
            (count, name) => $"Replaced {count:N0} missing {(count == 1 ? "prefab" : "prefabs")} in {name}.");
    }

    private void EditMissing(World world, string label, Func<EditSession, (PlacedPoiGroup Group, int Count)?> change, Func<int, string, string> done)
    {
        (PlacedPoiGroup Group, int Count)? result = null;
        if (!Run(world, label, session => result = change(session)) || result is not var (group, count)) return;
        // The selected piece can be one of those that went.
        Select(world.Prefabs.First(p => p.Group == group));
        _vm.Status = done(count, group.Name);
    }

    private PrefabGroup CaptureGroup(World world, PrefabInstance member, bool shown = false)
    {
        var bridges = Bridges?.Invoke();
        return new(world, Library, [member], [], bridges is null ? null : bridges.IsBridgePiece, bridges, Wilderness, shown,
            TunnelProject?.Invoke().Tunnels);
    }

    private void EditGroup(World world, PrefabInstance member, string label, Func<PrefabGroup, EditSession, string?> change, string? success = null)
    {
        var group = CaptureGroup(world, member);
        string? status = null;
        bool changed = false;
        if (Run(world, label, session =>
            {
                status = change(group, session);
                changed = session.HasChanges;
            }))
            Select(world.Prefabs.Contains(member) ? member : null);
        if ((status ?? (changed ? success : null)) is { } message) _vm.Status = message;
    }

    private void ShowGroup(World world, GroupLayout layout, IEnumerable<GridRect> replaced)
    {
        Rect MapRect(GridRect r) => new(r.X0, world.Size - r.Z1, r.X1 - r.X0, r.Z1 - r.Z0);
        _map.GroupSelection = new(null, layout.Prefabs.Select(t =>
        {
            var (width, depth) = Library.Find(t.Prefab.Name)?.Footprint(t.Spot.Rotation) ??
                t.Prefab.Group?.Facts?.GetValueOrDefault(t.Prefab.Name)?.Footprint(t.Spot.Rotation) ?? (1, 1);
            return (_map.FootprintMapRect(t.Spot.X, t.Spot.Z, width, depth), -1);
        }).ToArray(), [], replaced.Select(MapRect).ToArray());
    }

    private void Select(PrefabInstance? p)
    {
        // A different prefab on the map, or none: the card shows it and waits for no replacement.
        if (p is null || !ReferenceEquals(_selected, p)) _vm.EndReplacement();
        if (p is not null) SelectTunnel(null);
        _selected = p;
        _map.SelectedPrefab = p?.Group is null ? p : null;
        _map.GroupSelection = null;
        _vm.SelectedMapGroupName = p?.Group?.Name;
        _vm.SelectedMapPrefab = p is null ? null : Library.Find(p.Name);
        _vm.SelectedMapPrefabName = p?.Name ?? "";
        _vm.HasPrefabSelection = p is not null;
        _vm.SpawnSelection = ("", null);
        _vm.MissingPieces = [];
        if (p is null)
        {
            _vm.SelectedMapFacts = PrefabCardFacts.Empty;
            return;
        }
        if (p.Group is { } group && World is { } groupWorld)
        {
            var members = groupWorld.ShownPrefabs.Where(m => m.Group == group).ToArray();
            var bounds = PlacedGroupSites.BoundsOf(groupWorld, Library, group, members);
            var layout = CaptureGroup(groupWorld, p, shown: true).Layout(0, 0, 0);
            ShowGroup(groupWorld, layout with { Prefabs = layout.Prefabs.Where(t => t.Prefab.Group == group).ToArray() }, []);
            _vm.SelectedMapFacts = PrefabCardText.Group(members.Length, bounds.X1 - bounds.X0, bounds.Z1 - bounds.Z0,
                group.Ground, layout.Prefabs.Count - members.Length);
            var missing = MissingIn(group, members);
            int missingCount = missing.Sum(m => m.Count);
            _vm.CanRemoveMissing = missingCount < members.Length;
            _vm.MissingPiecesWarning = MissingGroupPieces.CardWarning(missingCount, members.Length);
            _vm.MissingPieces = missing;
            return;
        }
        var info = Library.Find(p.Name);
        if (info is null || World is not { } world)
        {
            _vm.SelectedMapFacts = PrefabCardText.Unknown;
            return;
        }
        var spot = new PrefabSpot(p.Position.X, p.Position.Y, p.Position.Z, p.Rotation);
        var ignore = PrefabPlacer.Contents(world, Library, p);
        ignore.Add(p);
        // Ground under a placed prefab was flattened (or is a lot), so only overlaps and water matter now.
        var problems = PrefabPlacer.Check(world, Library, info, spot, ignore, snappedToLot: true, TunnelProject?.Invoke().Tunnels);
        _vm.SelectedMapFacts = PrefabCardText.Placed(info, spot, problems, ignore.Count - 1, TownPois?.Invoke().CountInTown(p) ?? 0);
    }

    /// <summary>Selects a tunnel. Only one thing is selected at a time, so clear the prefab and the spawn point first.</summary>
    private void SelectTunnel(TunnelOutline? tunnel)
    {
        if (tunnel is null && _selectedTunnel is null) return;
        _selectedTunnel = tunnel?.Tunnel;
        _map.SelectedTunnel = _selectedTunnel;
        _vm.TunnelFacts = tunnel is null ? [] : TunnelText.Facts(tunnel);
    }

    /// <summary>The list of tunnels changed: drops the selection of one that is gone, or that another tool or world left behind.</summary>
    public void RefreshTunnel()
    {
        if (_selectedTunnel is not { } tunnel) return;
        // Undo and redo put copies of the records in the list.
        var outlines = _vm.Tunnels.Outlines;
        SelectTunnel(!_vm.IsSelectTool ? null : outlines.FirstOrDefault(o => ReferenceEquals(o.Tunnel, tunnel))
            ?? outlines.FirstOrDefault(o => TunnelTool.IsSame(o.Tunnel, tunnel)));
    }

    private void SelectSpawn(SpawnPoint? spawn)
    {
        if (spawn is not null) SelectTunnel(null);
        _selectedSpawn = spawn;
        _map.SelectedSpawn = spawn;
        _vm.SpawnSelection = SpawnSelectionText.For(spawn);
    }

    private static bool InsideWorld(World world, Point grid) =>
        grid.X >= 0 && grid.Y >= 0 && grid.X < world.Size && grid.Y < world.Size;

    /// <summary>Shows the Spawn tool's ghost where a click would add a spawn point: not over an existing one or during a drag.</summary>
    private void UpdateSpawnGhost()
    {
        (Point, float)? ghost = null;
        if (_vm.IsSpawnTool && !_vm.IsLandMode && !_spawnGrabbed && _pointerMap is { } m && World is { } world
            && new Rect(_map.RenderSize).Contains(_map.MapToScreen(m)))
        {
            var grid = new Point(m.X, world.Size - m.Y);
            if (InsideWorld(world, grid) && SpawnNear(world, grid) is null) ghost = (m, _spawnRotation);
        }
        _map.SpawnGhost = ghost;
    }

    /// <summary>Alt went down or up: redraws the ghost of the prefab being dragged or placed.</summary>
    public void SnappingChanged()
    {
        if (_dragging is not null && _dropSpot is not null && World is { } world) DragTo(world, _dragAt);
        else UpdateGhost();
    }

    /// <summary>Redraws the placement ghost under the mouse while a prefab is picked in the browser.</summary>
    public void UpdateGhost()
    {
        if (World is not { } world || !_vm.IsPrefabTool || _vm.PlacingPrefab is not { } info || _hover is not { } at)
        {
            ClearGhost();
            return;
        }
        var spot = PrefabPlacer.SpotAt(world, Library, info, (float)at.X, (float)at.Y, _vm.PrefabRotation, out var lot,
            snapTiles: Snaps, lotTurns: PickLotTurns(info), snapLots: Snaps);
        spot = Snapped(world, info, spot, lot, null);
        var covered = PrefabPlacer.Covered(world, Library, info, spot);
        var problems = PrefabPlacer.Check(world, Library, info, spot, covered, snappedToLot: lot is { Fits: true }, TunnelProject?.Invoke().Tunnels,
            _vm.PrefabFlatten);
        ShowGhost(info, spot, problems, lot, covered, covered);
    }

    /// <summary>Shows the prefab where it would land, with its facts. The prefabs in <paramref name="gone"/> won't be where they are now.</summary>
    private void ShowGhost(PrefabInfo info, PrefabSpot spot, List<string> problems, LotSnap? lot, List<PrefabInstance> covered,
        IReadOnlyCollection<PrefabInstance> gone)
    {
        var copies = World is { } world ? TownPois?.Invoke().CopiesAt(world, info, spot, gone) ?? [] : [];
        _map.PrefabGhost = Ghost(info, spot, problems.Count > 0, lot, covered) with { Copies = copies };
        string repeats = PrefabCardText.AlreadyInTown(copies.Count);
        _vm.PlacementText = Describe(info, spot, problems, lot) + (repeats.Length > 0 ? "\n" + repeats : "") + Replacing(covered, "\n");
    }

    private void ClearGhost()
    {
        _map.PrefabGhost = null;
        // No ghost, no facts: what to do is the card's instruction (MainViewModel.PlacementInstruction).
        _vm.PlacementText = "";
    }

    private PrefabGhost Ghost(PrefabInfo info, PrefabSpot spot, bool warning, LotSnap? lot, List<PrefabInstance> covered)
    {
        var (sx, sz) = info.Footprint(spot.Rotation);
        Rect? lotRect = lot is null ? null : _map.FootprintMapRect(lot.LotX, lot.LotZ, lot.Lot.Size.X, lot.Lot.Size.Z);
        var replaces = covered.Select(p =>
        {
            var (px, pz) = Library.Find(p.Name)?.Footprint(p.Rotation) ??
                StoredFor(p)?.Footprint(p.Rotation) ?? p.Group?.Facts?.GetValueOrDefault(p.Name)?.Footprint(p.Rotation) ??
                (WorldQuery.MissingPrefabSize, WorldQuery.MissingPrefabSize);
            return _map.FootprintMapRect(p.Position.X, p.Position.Z, px, pz);
        }).ToList();
        return new PrefabGhost(_map.FootprintMapRect(spot.X, spot.Z, sx, sz), info.FrontDirection(spot.Rotation), warning,
            lotRect, lot?.Fits ?? true, info, spot.Rotation) { Replaces = replaces };
    }

    private static readonly string[] Facing = ["north", "west", "south", "east"];

    private static string Describe(PrefabInfo info, PrefabSpot spot, List<string> problems, LotSnap? lot)
    {
        var (sx, sz) = info.Footprint(spot.Rotation);
        string text = $"{info.Name}\n{sx}×{sz} m, tier {info.DifficultyTier}, front faces {Facing[info.FrontDirection(spot.Rotation)]}\n"
                      + $"at {Where(spot)}, rotation {spot.Rotation}";
        if (lot is not null)
            text += lot.Fits ? $"\nIn a {lot.Lot.Size.X}×{lot.Lot.Size.Z} m lot, facing its street" : $"\nToo big for this {lot.Lot.Size.X}×{lot.Lot.Size.Z} m lot";
        if (problems.Count > 0) text += "\nWarning: " + string.Join(", ", problems);
        return text;
    }

    private static string Where(PrefabSpot s) => $"{PrefabCardText.Where(s)}, y {s.Y}";

    /// <summary>
    /// Discards any unfinished drag and drops selections that are no longer in the world. A selected spawn that undo or
    /// redo put back as a copy stays selected.
    /// </summary>
    public void Refresh(EditSession? rolledBack = null)
    {
        ClearDragStatus();
        _dragging = null;
        _groupDrag = null;
        _groupEdit = null;
        _dragTurns = 0;
        _dropSpot = null;
        _dropCovered = [];
        _map.HiddenPrefabs = null;
        _spawnGrabbed = false;
        if (_spawnSession is { } session)
        {
            _spawnSession = null;
            if (!ReferenceEquals(session, rolledBack))
            {
                session.Rollback();
                _map.InvalidateRegion(session.Bounds);
            }
        }
        if (World is not { } world || _selected is not null && !world.ShownPrefabs.Contains(_selected)) _selected = null;
        _selectedSpawn = World is { } w && _selectedSpawn is { } spawn ? SpawnHelper.FindCurrent(w, spawn) : null;
        // Each tool shows only its own selection.
        _map.SelectedPrefab = null;
        _map.GroupSelection = null;
        _vm.SelectedMapGroupName = null;
        _map.SelectedSpawn = null;
        _vm.SpawnSelection = ("", null);
        _vm.SelectedMapFacts = PrefabCardFacts.Empty;
        _vm.MissingPieces = [];
        _vm.HasPrefabSelection = false;
        if (_vm.IsPrefabTool) Select(_selected);
        else if (_vm.SelectedTool == EditorTool.Spawn) SelectSpawn(_selectedSpawn);
        else if (_vm.IsSelectTool && _selectedSpawn is not null) SelectSpawn(_selectedSpawn);
        else if (_vm.IsSelectTool) Select(_selected);
        RefreshTunnel();
        if (!_vm.IsSelectTool && !_map.IsPanning && _map.Cursor == Cursors.Hand) _map.Cursor = null;
        UpdateGhost();
        UpdateSpawnGhost();
        _map.InvalidateVisual();
    }

    private bool Commit(EditSession session)
    {
        _map.InvalidateRegion(session.Bounds);
        _map.InvalidateVisual();
        return _edits.Commit(session);
    }

    /// <summary>Runs one edit as a transaction; false if it failed and was rolled back.</summary>
    private bool Run(World world, string name, Action<EditSession> change, EventHandler? onCommitted = null)
    {
        var session = _edits.Begin(world, name);
        if (!_edits.Step(session, change)) return false;
        if (Commit(session)) onCommitted?.Invoke(this, EventArgs.Empty);
        return true;
    }
}
