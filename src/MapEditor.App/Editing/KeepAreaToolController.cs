using System.Windows;
using System.Windows.Media;
using MapEditor.App.Map;
using MapEditor.Core.Edit;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.App.Editing;

/// <summary>
/// The Generate panel's Keep areas on the map: draws, selects, moves, resizes and deletes them, each as one undo step (#1006). Areas
/// are picked up only while this tool is on, so what stands in them can still be worked on with the others.
/// </summary>
internal sealed class KeepAreaToolController
{
    private static readonly IReadOnlyList<KeepArea> None = [];

    /// <summary>An area with its cells as they are drawn, in map coordinates.</summary>
    private sealed record Item(KeepAreaShape Shape, Geometry Cells);

    /// <summary>A press and the drag after it. Of is the area that is moved or resized, or null for a new one.</summary>
    private sealed record Drag(Point Start, Item? Of)
    {
        /// <summary>The sides that a handle moves, or null to move the area.</summary>
        public (int X, int Z)? Sides { get; init; }

        /// <summary>The line of a new outline.</summary>
        public List<Point>? Trace { get; init; }

        /// <summary>The area as it would be on release.</summary>
        public KeepArea? Result { get; set; }
    }

    private readonly MapView _map;
    private readonly MainViewModel _vm;
    private readonly EditRunner _edits;
    private World? _world;
    private int _cell;
    private IReadOnlyList<KeepArea> _areas = None;
    private List<Item> _items = [];
    private Guid? _selected;
    private Drag? _drag;
    private bool _ownsCursor;
    private (IReadOnlyList<KeepArea> Areas, int Cell, int Selected, bool Shown, bool Handles)? _drawn;

    public KeepAreaToolController(MapView map, MainViewModel vm, EditRunner edits)
    {
        (_map, _vm, _edits) = (map, vm, edits);
        map.ToolInput += OnToolInput;
        map.CursorMoved += (_, point) => UpdateCursor(point);
        G.KeepAreaPicked += Select;
    }

    private GenerateViewModel G => _vm.Generate;

    public World? World
    {
        get => _world;
        set
        {
            _world = value;
            (_areas, _items, _selected, _drag) = (None, [], null, null);
            G.ShowKeepAreas([]);
            Refresh();
        }
    }

    public bool IsDragging => _drag is not null;

    private int SelectedIndex => _selected is { } id ? _items.FindIndex(i => i.Shape.Area.Id == id) : -1;

    private Item? Selected => SelectedIndex is >= 0 and var i ? _items[i] : null;

    public void Select(int index)
    {
        _selected = index >= 0 && index < _items.Count ? _items[index].Shape.Area.Id : null;
        Refresh();
    }

    /// <summary>The box round an area, in map coordinates.</summary>
    public Rect? BoundsOf(int index) => index >= 0 && index < _items.Count ? MapRect(_items[index].Shape.Bounds) : null;

    /// <summary>Reads the areas again after an edit, undo or another world, and shows them while the Generate tab or this tool is in use.</summary>
    public void Refresh()
    {
        var areas = _world is null ? None : G.Settings.KeepAreas;
        int cell = _world is null ? 8 : KeepArea.CellOf(_world);
        if (!ReferenceEquals(areas, _areas) || cell != _cell)
        {
            var known = _cell == cell ? _items.ToDictionary(i => i.Shape.Area.Id) : [];
            StopDrag();
            (_areas, _cell) = (areas, cell);
            _items = [.. areas.Select(a => known.TryGetValue(a.Id, out var item) && ReferenceEquals(item.Shape.Area, a) ? item : MakeItem(a))];
            G.ShowKeepAreas([.. _items.Select(i => i.Shape)]);
        }
        if (!_vm.IsKeepAreaTool || !G.CanEdit) StopDrag();
        if (Selected is null) _selected = null;
        G.ShowSelectedKeepArea(SelectedIndex);
        _vm.SelectedKeepAreaIsBox = Selected?.Shape.Area.IsBox;
        if (!_vm.IsKeepAreaTool) UpdateCursor(null);
        Show();
    }

    /// <summary>Esc: stops the drag, or clears the selection. False if there was neither.</summary>
    public bool Cancel()
    {
        if (_drag is not null) EndDrag();
        else if (Selected is not null) Select(-1);
        else return false;
        return true;
    }

    public void DeleteSelected()
    {
        if (_drag is null && SelectedIndex is >= 0 and var i) Delete(i);
    }

    public bool Delete(int index)
    {
        if (!G.CanEdit || index < 0 || index >= _areas.Count) return false;
        return Commit("Delete Keep area", [.. _areas.Where((_, i) => i != index)], null, $"Deleted Area {index + 1}. Undo (Ctrl+Z) brings it back.");
    }

    private bool Commit(string name, IReadOnlyList<KeepArea> areas, KeepArea? select, string status)
    {
        if (_world is not { } world) return false;
        var settings = G.Settings;
        if (!_edits.Run(world, name, session => GeneratorEditState.SetKeepAreas(session, settings, areas))) return false;
        _selected = select?.Id;
        Refresh();
        _vm.Status = status;
        return true;
    }

    private void OnToolInput(object? sender, ToolInputEventArgs e)
    {
        if (_world is not { } world || !_vm.IsKeepAreaTool) return;
        if (e.CaptureLost)
        {
            if (_drag is not null) EndDrag();
            return;
        }
        if (e.Phase == ToolPhase.Down)
        {
            if (G.CanEdit) Press(world, e.MapPoint);
            return;
        }
        if (_drag is not { } drag) return;
        if (!e.DragThresholdPassed)
        {
            if (e.Phase != ToolPhase.Up) return;
            // A click: on an area it has selected that one already.
            if (drag.Of is null) _selected = null;
            EndDrag();
            UpdateCursor(e.MapPoint);
            return;
        }

        int byX = (int)Math.Round(e.MapPoint.X - drag.Start.X), byZ = (int)Math.Round(drag.Start.Y - e.MapPoint.Y);
        if (drag.Of is { Shape.Area: var area })
            drag.Result = drag.Sides is var (x, z) ? KeepAreaEdit.Resize(area, x, z, byX, byZ, world.Size, _cell)
                : KeepAreaEdit.Move(area, byX, byZ, world.Size, _cell);
        else if (drag.Trace is { } trace)
            trace.Add(new(Math.Clamp(e.MapPoint.X, 0, world.Size), Math.Clamp(e.MapPoint.Y, 0, world.Size)));
        else drag.Result = KeepAreaEdit.Rectangle(Grid(drag.Start), Grid(e.MapPoint), world.Size, _cell);

        if (e.Phase == ToolPhase.Move)
        {
            Show();
            return;
        }
        if (drag.Trace is { } line) drag.Result = KeepAreaEdit.Outline(line.Select(Grid), world.Size, _cell);
        Release(drag);
        UpdateCursor(e.MapPoint);
    }

    private void Press(World world, Point at)
    {
        if (Selected is { Shape: { Area.IsBox: true } shape } box && ResizeHandles.Hit(at, MapRect(shape.Bounds), _map.Scale) is { } handle)
        {
            var rect = MapRect(shape.Bounds);
            UpdateCursor(at);
            _drag = new(at, box)
            {
                Sides = (handle.X == rect.Left ? -1 : handle.X == rect.Right ? 1 : 0, handle.Y == rect.Bottom ? -1 : handle.Y == rect.Top ? 1 : 0),
            };
            return;
        }
        int hit = KeepAreaShape.SmallestAt([.. _items.Select(i => i.Shape)], Grid(at));
        if (hit >= 0)
        {
            Select(hit);
            _drag = new(at, _items[hit]);
        }
        else if (new Rect(0, 0, world.Size, world.Size).Contains(at)) _drag = new(at, null) { Trace = _vm.KeepAreaOutline ? [at] : null };
    }

    private void Release(Drag drag)
    {
        _drag = null;
        if (drag.Result is not { } result)
        {
            _selected = null;
            Refresh();
            _vm.Status = "That is too small for a Keep area. Draw a larger one.";
        }
        else if (drag.Of is not { Shape.Area: var old })
            Commit("Draw Keep area", [.. _areas, result], result, $"Added Area {_areas.Count + 1}. No Generate stage changes anything in it.");
        else if (!ReferenceEquals(result, old))
        {
            bool moved = drag.Sides is null;
            Commit(moved ? "Move Keep area" : "Resize Keep area", [.. _areas.Select(a => ReferenceEquals(a, old) ? result : a)], result,
                $"{(moved ? "Moved" : "Resized")} Area {_items.IndexOf(drag.Of) + 1}.");
        }
        // Also after an edit that failed or changed nothing: the map can still show the drag.
        _drawn = null;
        Show();
    }

    private void EndDrag()
    {
        StopDrag();
        _drawn = null;
        Refresh();
    }

    // The map lets go of the mouse too, so that the rest of the drag doesn't go to another tool.
    private void StopDrag()
    {
        if (_drag is null) return;
        _drag = null;
        if (_map.IsMouseCaptured) _map.ReleaseMouseCapture();
    }

    private void UpdateCursor(Point? point)
    {
        if (_drag is not null || _map.IsPanning) return;
        var cursor = _vm.IsKeepAreaTool && G.CanEdit && point is { } at && Selected is { Shape: { Area.IsBox: true } shape }
            && MapRect(shape.Bounds) is var rect && ResizeHandles.Hit(at, rect, _map.Scale) is { } handle ? ResizeHandles.CursorFor(rect, handle) : null;
        // Another tool can have set its own.
        if (cursor is null && !_ownsCursor) return;
        _map.Cursor = cursor;
        _ownsCursor = cursor is not null;
    }

    private void Show()
    {
        bool shown = _world is not null && (_vm.IsKeepAreaTool || _vm.ShowSidePanel && _vm.SidePanelTab == MainViewModel.GenerateTab);
        bool handles = _vm.IsKeepAreaTool && G.CanEdit;
        var state = (_areas, _cell, SelectedIndex, shown, handles);
        if (_drag is null && _drawn == state) return;
        _drawn = _drag is null ? state : null;
        if (!shown || _items.Count == 0 && _drag is null)
        {
            if (_map.KeepAreas is not null) _map.KeepAreas = null;
            return;
        }

        var pictures = _items.Select(i => Picture(i, default)).ToList();
        int selected = SelectedIndex;
        if (_drag is { Of: { } of, Result: { } changed })
            // The cells of an area that moves stay the same, so its picture only needs another place.
            pictures[_items.IndexOf(of)] = _drag.Sides is not null ? Picture(MakeItem(changed), default)
                : Picture(of, new(changed.Points[0].X - of.Shape.Area.Points[0].X, of.Shape.Area.Points[0].Z - changed.Points[0].Z));
        else if (_drag is { Of: null, Result: { } added })
        {
            selected = pictures.Count;
            pictures.Add(Picture(MakeItem(added), default));
        }
        _map.KeepAreas = new(pictures, selected, handles, _drag?.Trace is { Count: > 1 } trace ? trace : null);
    }

    private KeepAreaPicture Picture(Item item, Vector offset)
    {
        var (shape, middle) = (item.Shape, item.Shape.Middle);
        return new(item.Cells, Rect.Offset(MapRect(shape.Bounds), offset), MapPoint(middle) + offset, offset, shape.Area.IsBox);
    }

    private Item MakeItem(KeepArea area)
    {
        var shape = new KeepAreaShape(area, _world!.Size, _cell);
        var cells = new StreamGeometry { FillRule = FillRule.EvenOdd };
        using (var context = cells.Open())
            foreach (var line in shape.Edges())
            {
                context.BeginFigure(MapPoint(line[0]), isFilled: true, isClosed: true);
                context.PolyLineTo([.. line.Skip(1).Select(MapPoint)], isStroked: true, isSmoothJoin: false);
            }
        cells.Freeze();
        return new(shape, cells);
    }

    private LandPoint Grid(Point map) => new((int)Math.Floor(map.X), (int)Math.Floor(_world!.Size - map.Y));
    private Point MapPoint(LandPoint p) => new(p.X, _world!.Size - p.Z);
    private Rect MapRect(GridRect r) => new(r.X0, _world!.Size - r.Z1, r.X1 - r.X0, r.Z1 - r.Z0);
}
