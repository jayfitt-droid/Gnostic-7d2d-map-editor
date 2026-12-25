using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using MapEditor.App.Map;
using MapEditor.Core.Messages;
using MapEditor.Core.Ops;
using MapEditor.Core.Rendering;

namespace MapEditor.App.Editing;

/// <summary>Edits a draft and shows its coastline without changing the world.</summary>
public sealed partial class LandToolController(MapView map, MainViewModel vm) : ObservableObject
{
    private LandDrawingHistory? _history;
    private int _size;
    private Drag? _drag;
    private Map.LandTrace? _trace;
    private BrushDrag? _brushDrag;
    private int _brushSize = 192;
    private LandBox? _sliderBox;
    private int _selectedIndex = -1;
    private LandPreviewRequest? _pendingPreview;
    private int _previewRequests;
    private int _finishedTraceRequest = int.MaxValue;
    private bool _rendering;
    private int _previewSession;
    private bool _rejectionDialogPending;
    private readonly HashSet<LandTool> _usedBrushes = [];

    private sealed record Drag(Point Start, int Index, LandBox Box, Point? Handle)
    {
        public Point Last { get; init; } = Start;
    }

    private sealed record LandPreviewRequest(int Size, LandDrawing Drawing, int Session, int Id);
    private sealed record BrushDrag(List<LandPoint> Points, int Radius, bool Erase);

    public event EventHandler? HistoryChanged;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(RectangleTool), nameof(OutlineTool), nameof(BrushTool),
        nameof(EraseTool), nameof(SelectTool), nameof(UsesBrush), nameof(PictureTool), nameof(PanelTitle), nameof(Card))]
    private LandTool _tool;

    public bool RectangleTool { get => Tool == LandTool.Rectangle; set { if (value) Tool = LandTool.Rectangle; } }
    public bool OutlineTool { get => Tool == LandTool.Outline; set { if (value) Tool = LandTool.Outline; } }
    public bool BrushTool { get => Tool == LandTool.Brush; set { if (value) Tool = LandTool.Brush; } }
    public bool EraseTool { get => Tool == LandTool.Erase; set { if (value) Tool = LandTool.Erase; } }
    public bool SelectTool { get => Tool == LandTool.Select; set { if (value) Tool = LandTool.Select; } }
    public bool UsesBrush => BrushTool || EraseTool;

    public string PanelTitle => IsTracing ? "Trace picture" : SelectTool ? "Select boxes" : Tool.ToString();
    /// <summary>What the map card says about the tool.</summary>
    public ToolCard Card => ToolCards.Land(Tool, HasPicture, HasBoxes, HasSelection, IsTracing, PickSeaColour, _usedBrushes.Contains(Tool));

    /// <summary>The tool's icon on the map card, as in the Land toolbar.</summary>
    public Geometry Icon => Tool switch
    {
        _ when IsTracing => Icons.Picture,
        LandTool.Rectangle => Icons.Rectangle,
        LandTool.Outline => Icons.Outline,
        LandTool.Brush => Icons.Brush,
        LandTool.Erase => Icons.Erase,
        LandTool.Picture => Icons.Picture,
        _ => Icons.Cursor,
    };

    public int BrushSize
    {
        get => _brushSize;
        set
        {
            int radius = Math.Clamp((int)Math.Round(value / 2.0), LandStroke.MinBrushRadius, LandStroke.MaxBrushRadius);
            if (SetProperty(ref _brushSize, radius * 2)) UpdateBrushCursor();
        }
    }

    partial void OnToolChanged(LandTool oldValue, LandTool newValue)
    {
        if (_brushDrag is not null || _pictureDrag is not null
            || (newValue == LandTool.Picture && (_drag is not null || _trace is not null)))
            CancelGesture();
        UpdateBrushCursor();
        if (newValue is LandTool.Outline or LandTool.Brush or LandTool.Erase or LandTool.Picture) SelectedIndex = -1;
        ShowPicture();
        if (PictureTool) ShowPictureStatus();
        else if (oldValue == LandTool.Picture) vm.Status = "Draw the land, then click Build World.";
        map.Cursor = null;
    }

    private void UpdateBrushCursor()
    {
        if (map.LandPreview is { } preview)
            map.LandPreview = preview with
            {
                Brush = UsesBrush && !IsTracing ? new(_brushDrag is { } drag ? drag.Radius * 2 : BrushSize) : null,
            };
    }

    public IReadOnlyList<string> BoxNames { get; private set; } = [];
    public bool HasBoxes => BoxNames.Count > 0;

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            if (!SetProperty(ref _selectedIndex, value)) return;
            // A box picked from the list needs the Select boxes tool for its handles.
            if (value >= 0 && (OutlineTool || UsesBrush || PictureTool)) Tool = LandTool.Select;
            ShowBoxes();
            RefreshOptions();
        }
    }

    public string? UndoName => _history?.UndoName;
    public string? RedoName => _history?.RedoName;
    public bool IsDragging => _drag is not null || _sliderBox is not null || _trace is not null || _brushDrag is not null
        || _pictureDrag is not null;
    public bool IsDraggingOrTracing => IsDragging || IsTracing;

    private LandBox? SelectedBox => _sliderBox ?? (_history is { } h && _selectedIndex >= 0 && _selectedIndex < h.Boxes.Count
        ? h.Boxes[_selectedIndex] : null);

    public bool HasSelection => SelectedBox is not null;
    public string BoxSize => SelectedBox is { } b ? $"{b.X1 - b.X0:N0} × {b.Z1 - b.Z0:N0} m" : "";
    public bool WarnSmallBox => SelectedBox is { CutsWater: false } b
        && (double)(b.X1 - b.X0) * (b.Z1 - b.Z0) * (b.Fill / 100.0) < 360 * 360;

    public int CoastSeed
    {
        get => SelectedBox?.Seed ?? 1;
        set { if (SelectedBox is { } b) ChangeBox(b with { Seed = value }, "change coast seed"); }
    }

    public int Fill
    {
        get => SelectedBox?.Fill ?? LandBox.MinFill;
        set { if (SelectedBox is { } b) ChangeBox(b with { Fill = Math.Clamp(value, LandBox.MinFill, LandBox.MaxFill) }, "change fill"); }
    }

    public int Roughness
    {
        get => SelectedBox?.Roughness ?? 0;
        set { if (SelectedBox is { } b) ChangeBox(b with { Roughness = Math.Clamp(value, 0, 100) }, "change roughness"); }
    }

    public void Begin(int size, LandDrawing? drawing, LandGuide? guide)
    {
        _landSession++;
        _size = size;
        _history = new(drawing);
        Tool = _history.Boxes.Count > 0 ? LandTool.Select : LandTool.Rectangle;
        map.Cursor = null;
        map.LandPreview = new(null, [], null);
        RefreshDrawing(-1);
        LoadPicture(guide);
    }

    public void End()
    {
        ClosePictureTrace();
        _traceCache.Clear();
        _landSession++;
        _history = null;
        _drag = null;
        _trace = null;
        _brushDrag = null;
        _pictureDrag = null;
        _guide = null;
        _picture = null;
        _sliderBox = null;
        _pendingPreview = null;
        _previewSession++;
        map.LandPreview = null;
        map.Cursor = null;
    }

    public LandDrawing? Snapshot() => _history?.Snapshot();

    public void UndoOrRedo(bool redo)
    {
        if (IsDraggingOrTracing || _history is not { } h || !(redo ? h.Redo() : h.Undo())) return;
        DrawingChanged(Math.Min(SelectedIndex, h.Boxes.Count - 1));
    }

    public void Reroll()
    {
        if (SelectedBox is not { } box) return;
        int seed;
        do seed = Random.Shared.Next(1, 1_000_000); while (seed == box.Seed);
        ChangeBox(box with { Seed = seed }, "re-roll coast");
    }

    public void Delete()
    {
        if (_history is not { } history || !HasSelection || IsDraggingOrTracing) return;
        history.Delete(SelectedIndex);
        DrawingChanged(-1);
    }

    public void BeginSlider() => _sliderBox = SelectedBox;

    public void EndSlider(string name, bool cancelled)
    {
        if (_sliderBox is not { } box || _history is not { } h) return;
        _sliderBox = null;
        if (!cancelled && SelectedIndex >= 0 && h.Replace(SelectedIndex, box, name))
            DrawingChanged(SelectedIndex);
        else RefreshDrawing(SelectedIndex);
    }

    private void ChangeBox(LandBox box, string name)
    {
        if (_history is not { } h || _drag is not null || box == SelectedBox) return;
        if (_sliderBox is not null)
        {
            _sliderBox = box;
            RefreshOptions();
            ShowDrawing(SnapshotWith(box, SelectedIndex));
            return;
        }
        h.Replace(SelectedIndex, box, name);
        RefreshOptions();
        ShowDrawing(h.Snapshot());
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    public void CancelGesture()
    {
        map.Cursor = null;
        if (_pictureDrag is not null)
        {
            _pictureDrag = null;
            ShowPicture();
            return;
        }
        if (_brushDrag is not null && _history is { } history)
        {
            _brushDrag = null;
            UpdateBrushCursor();
            _previewSession++;
            ShowDrawing(history.Snapshot());
            return;
        }
        if (_trace is not null)
        {
            ClearTrace();
            return;
        }
        if (_drag is null)
        {
            SelectedIndex = -1;
            return;
        }
        _drag = null;
        if (_history is { } h) ShowDrawing(h.Snapshot());
    }

    public void OnToolInput(object? sender, ToolInputEventArgs e)
    {
        if (_history is not { } h) return;
        if (IsTracing)
        {
            if (!vm.IsBusy) PictureTraceInput(e);
            return;
        }
        if (e.CaptureLost)
        {
            if (_drag is not null || _trace is not null || _brushDrag is not null || _pictureDrag is not null) CancelGesture();
            return;
        }
        if (vm.IsBusy) return;
        if (PictureTool)
        {
            PictureInput(e);
            return;
        }
        if (_trace is not null || (OutlineTool && _drag is null))
        {
            OutlineInput(h, e);
            return;
        }
        if (_brushDrag is not null || (UsesBrush && _drag is null))
        {
            BrushInput(h, e);
            return;
        }

        var pos = Snap(e.MapPoint);
        if (e.Phase == ToolPhase.Down)
        {
            bool cuts = (e.Modifiers & ModifierKeys.Alt) != 0;
            if (!cuts && HitBoxHandle(e.MapPoint, h.Boxes) is { } hit)
            {
                SelectedIndex = hit.Index;
                var box = h.Boxes[hit.Index];
                _drag = new(pos, hit.Index, box, hit.Handle);
                map.Cursor = ResizeCursor(MapRect(box), hit.Handle);
                return;
            }

            if (e.MapPoint.X < 0 || e.MapPoint.Y < 0 || e.MapPoint.X > _size || e.MapPoint.Y > _size) return;
            if (!SelectTool || cuts)
            {
                // Choose the seed once, so the preview uses the same coast throughout the drag.
                _drag = new(pos, -1, new LandBox(0, 0, 0, 0, cuts, Random.Shared.Next(1, 1_000_000)), null);
                return;
            }

            SelectedIndex = HitBox(e.MapPoint, h.Boxes);
            if (SelectedBox is { } picked) _drag = new(pos, SelectedIndex, picked, null);
            return;
        }

        if (_drag is not { } drag) return;
        if (drag.Index >= 0 && !e.DragThresholdPassed)
        {
            if (e.Phase == ToolPhase.Up)
            {
                _drag = null;
                UpdateCursor(e.MapPoint);
            }
            return;
        }
        if (e.Phase == ToolPhase.Move)
        {
            if (pos == drag.Last) return;
            _drag = drag with { Last = pos };
            var changed = DragBox(drag, pos);
            ShowDrawing(SnapshotWith(changed, drag.Index), drag.Index < 0 ? h.Boxes.Count : drag.Index);
            return;
        }

        _drag = null;
        var finalBox = DragBox(drag, pos);
        if (drag.Index < 0 && finalBox.Bounds.IsEmpty)
        {
            RefreshDrawing(HitBox(e.MapPoint, h.Boxes));
            UpdateCursor(e.MapPoint);
            return;
        }
        if (drag.Index < 0)
        {
            h.Add(finalBox);
            DrawingChanged(h.Boxes.Count - 1);
            UpdateCursor(e.MapPoint);
            return;
        }
        if (h.Replace(drag.Index, finalBox, drag.Handle is null ? "move box" : "resize box"))
            DrawingChanged(drag.Index);
        else RefreshDrawing(drag.Index);
        UpdateCursor(e.MapPoint);
    }

    private void BrushInput(LandDrawingHistory history, ToolInputEventArgs e)
    {
        var point = e.MapPoint;
        if (e.Phase == ToolPhase.Down)
        {
            if (!new Rect(0, 0, _size, _size).Contains(point)) return;
            _brushDrag = new([], BrushSize / 2, EraseTool);
        }
        if (_brushDrag is not { } drag) return;

        var at = new LandPoint((int)Math.Round(point.X), (int)Math.Round(_size - point.Y)).Clamp(_size);
        // Until the pointer passes the drag distance, it is a click: paint one dot where the button went down.
        if (e.Phase != ToolPhase.Down && !e.DragThresholdPassed)
        {
            if (e.Phase == ToolPhase.Move) return;
            at = drag.Points[0];
        }
        if (drag.Points.Count > 0 && drag.Points[^1] == at)
        {
            if (e.Phase == ToolPhase.Move) return;
        }
        else if (drag.Points.Count >= 2 && Near(drag.Points[^2], at, Math.Max(4, drag.Radius / 4.0)))
            drag.Points[^1] = at; // Thin as the stroke grows, so each move costs the same however long the drag is.
        else
            drag.Points.Add(at);
        var stroke = LandStroke.FromBrush(drag.Erase, drag.Points, drag.Radius, _size);
        if (e.Phase == ToolPhase.Up)
        {
            _brushDrag = null;
            UpdateBrushCursor();
            if (stroke is null)
            {
                ShowDrawing(history.Snapshot());
                RejectStroke("The brush is too small to paint here", "Make it larger.");
                return;
            }
            if (!AddStroke(history, stroke)) ShowDrawing(history.Snapshot());
            else if (_usedBrushes.Add(drag.Erase ? LandTool.Erase : LandTool.Brush)) OnPropertyChanged(nameof(Card));
        }
        else
        {
            var drawing = history.Snapshot();
            if (stroke is not null) drawing.Strokes.Add(stroke with { Order = history.NextOrder });
            ShowDrawing(drawing);
        }
    }

    private void OutlineInput(LandDrawingHistory history, ToolInputEventArgs e)
    {
        var point = e.MapPoint;
        if (e.Phase == ToolPhase.Down)
        {
            if (!new Rect(0, 0, _size, _size).Contains(point)) return;
            SelectedIndex = -1;
            _trace = new([point], (e.Modifiers & ModifierKeys.Alt) != 0);
        }
        else if (_trace is { } trace)
        {
            trace.Points.Add(new(Math.Clamp(point.X, 0, _size), Math.Clamp(point.Y, 0, _size)));
            if (e.Phase == ToolPhase.Up)
            {
                ClearTrace();
                var stroke = LandStroke.FromTrace(trace.CutsWater,
                    trace.Points.Select(p => new LandPoint((int)Math.Round(p.X), (int)Math.Round(_size - p.Y))), _size);
                if (stroke is null)
                {
                    RejectStroke("The outline is too small", "Draw a larger outline.");
                    return;
                }
                if (!AddStroke(history, stroke)) return;
                // Keep the finished outline on the map until the coast preview with it is ready.
                if (map.LandPreview is { } shown) map.LandPreview = shown with { Trace = trace };
                _finishedTraceRequest = _previewRequests;
                return;
            }
        }
        if (map.LandPreview is { } preview) map.LandPreview = preview with { Trace = _trace };
    }

    private static bool Near(LandPoint a, LandPoint b, double distance)
    {
        double dx = (double)a.X - b.X, dz = (double)a.Z - b.Z;
        return dx * dx + dz * dz < distance * distance;
    }

    /// <summary>
    /// Adds the stroke, unless it is land that the cleanup would remove completely. Kept, such a stroke would stay
    /// unseen in the drawing and then show up when a later stroke joins it.
    /// </summary>
    private bool AddStroke(LandDrawingHistory history, LandStroke stroke)
    {
        if (!stroke.CutsWater && stroke.CellCount(_size, LandShapes.MinPatchCells) < LandShapes.MinPatchCells)
        {
            var drawing = history.Snapshot();
            drawing.Strokes.Add(stroke with { Order = history.NextOrder });
            if (LandShapes.Build(_size, new LandShape { Kind = LandShapeKind.Drawn, Drawing = drawing }) is { } field
                && !stroke.KeepsLand(field))
            {
                RejectStroke("Land smaller than about 360 × 360 m is removed", "Draw it larger or join it to other land.");
                return false;
            }
        }
        history.AddStroke(stroke);
        DrawingChanged(-1);
        vm.Status = "Draw the land, then click Build World.";
        return true;
    }

    private void RejectStroke(string reason, string advice)
    {
        vm.Status = $"{reason}. {advice}";
        if (_rejectionDialogPending) return;
        _rejectionDialogPending = true;

        // Let MapView finish the gesture and release mouse capture before opening a modal dialog.
        _ = map.Dispatcher.BeginInvoke(() =>
        {
            try
            {
                ThemedMessageBox.Show(Window.GetWindow(map), new(reason, advice), "Land", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            finally
            {
                _rejectionDialogPending = false;
            }
        });
    }

    private void ClearTrace()
    {
        _trace = null;
        if (map.LandPreview is { } preview) map.LandPreview = preview with { Trace = null };
    }

    private int HitBox(Point point, IReadOnlyList<LandBox> boxes)
    {
        if (SelectedBox is { } selected && MapRect(selected).Contains(point)) return SelectedIndex;
        for (int i = boxes.Count - 1; i >= 0; i--)
            if (MapRect(boxes[i]).Contains(point)) return i;
        return -1;
    }

    private (int Index, Point Handle)? HitBoxHandle(Point point, IReadOnlyList<LandBox> boxes)
    {
        if (SelectedBox is { } selected && HitHandle(point, MapRect(selected)) is { } handle)
            return (SelectedIndex, handle);
        if (SelectTool)
            for (int i = boxes.Count - 1; i >= 0; i--)
                if (i != SelectedIndex && HitHandle(point, MapRect(boxes[i])) is { } other)
                    return (i, other);
        return null;
    }

    private Point? HitHandle(Point point, Rect rect, bool cornersOnly = false)
    {
        double grab = 8 / map.Scale, nearest = double.PositiveInfinity;
        Point? picked = null;
        foreach (var handle in LandPreview.ResizeHandles(rect, cornersOnly))
        {
            var offset = point - handle;
            if (Math.Abs(offset.X) > grab || Math.Abs(offset.Y) > grab || offset.LengthSquared >= nearest) continue;
            nearest = offset.LengthSquared;
            picked = handle;
        }
        return picked;
    }

    public void UpdateCursor(Point? point)
    {
        if (_history is not { } h || IsDraggingOrTracing || map.IsPanning) return;
        if (PictureTool)
        {
            map.Cursor = !vm.IsBusy && point is { } position ? PictureCursor(position) : null;
            return;
        }
        map.Cursor = !OutlineTool && !UsesBrush && !vm.IsBusy && (Keyboard.Modifiers & ModifierKeys.Alt) == 0 && point is { } at
            && HitBoxHandle(at, h.Boxes) is { } hit ? ResizeCursor(MapRect(h.Boxes[hit.Index]), hit.Handle) : null;
    }

    private static Cursor ResizeCursor(Rect box, Point handle)
    {
        bool horizontal = handle.X == box.Left || handle.X == box.Right;
        bool vertical = handle.Y == box.Top || handle.Y == box.Bottom;
        if (!horizontal) return Cursors.SizeNS;
        if (!vertical) return Cursors.SizeWE;
        return (handle.X == box.Left) == (handle.Y == box.Top) ? Cursors.SizeNWSE : Cursors.SizeNESW;
    }

    private LandBox DragBox(Drag drag, Point point)
    {
        if (drag.Index < 0) return WithRect(drag.Box, new Rect(drag.Start, point));
        var r = MapRect(drag.Box);
        var delta = point - drag.Start;
        if (drag.Handle is not { } handle)
        {
            r.Offset(Math.Clamp(delta.X, -r.Left, _size - r.Right), Math.Clamp(delta.Y, -r.Top, _size - r.Bottom));
            return WithRect(drag.Box, r);
        }

        double minWidth = Math.Min(r.Width, LandField.Cell), minDepth = Math.Min(r.Height, LandField.Cell);
        double left = handle.X == r.Left ? Math.Clamp(r.Left + delta.X, 0, r.Right - minWidth) : r.Left;
        double right = handle.X == r.Right ? Math.Clamp(r.Right + delta.X, r.Left + minWidth, _size) : r.Right;
        double top = handle.Y == r.Top ? Math.Clamp(r.Top + delta.Y, 0, r.Bottom - minDepth) : r.Top;
        double bottom = handle.Y == r.Bottom ? Math.Clamp(r.Bottom + delta.Y, r.Top + minDepth, _size) : r.Bottom;
        return WithRect(drag.Box, new Rect(new Point(left, top), new Point(right, bottom)));
    }

    private Point Snap(Point point)
    {
        double Cell(double n) => Math.Clamp(Math.Round(n / LandField.Cell) * LandField.Cell, 0, _size);
        return new(Cell(point.X), Cell(point.Y));
    }

    private Rect MapRect(LandBox b) => new(b.X0, _size - b.Z1, b.X1 - b.X0, b.Z1 - b.Z0);

    private LandBox WithRect(LandBox b, Rect r) =>
        b with { X0 = (int)r.Left, X1 = (int)r.Right, Z0 = _size - (int)r.Bottom, Z1 = _size - (int)r.Top };

    private LandDrawing SnapshotWith(LandBox box, int index)
    {
        var history = _history!;
        var drawing = history.Snapshot();
        if (index < 0) drawing.Boxes.Add(box with { Order = history.NextOrder });
        else drawing.Boxes[index] = box;
        return drawing;
    }

    private void DrawingChanged(int selected)
    {
        RefreshDrawing(selected);
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RefreshDrawing(int selected)
    {
        if (_history is not { } h) return;
        BoxNames = h.Boxes.Select((b, i) => $"{i + 1}. {(b.CutsWater ? "Water" : "Land")}").ToList();
        OnPropertyChanged(nameof(BoxNames));
        OnPropertyChanged(nameof(HasBoxes));
        _selectedIndex = selected;
        OnPropertyChanged(nameof(SelectedIndex));
        RefreshOptions();
        ShowDrawing(h.Snapshot());
    }

    private void RefreshOptions()
    {
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(Card));
        OnPropertyChanged(nameof(BoxSize));
        OnPropertyChanged(nameof(WarnSmallBox));
        OnPropertyChanged(nameof(CoastSeed));
        OnPropertyChanged(nameof(Fill));
        OnPropertyChanged(nameof(Roughness));
    }

    private void ShowBoxes(IReadOnlyList<LandBox>? boxes = null, int? selected = null)
    {
        if (_history is not { } h || map.LandPreview is not { } current) return;
        map.LandPreview = current with
        {
            Boxes = (boxes ?? h.Boxes).Select(b => (MapRect(b), b.CutsWater)).ToArray(),
            Selected = selected ?? SelectedIndex,
        };
    }

    private void ShowDrawing(LandDrawing drawing, int? selected = null)
    {
        ShowBoxes(drawing.Boxes, selected);
        _pendingPreview = new(_size, drawing, _previewSession, ++_previewRequests);
        if (!_rendering) _ = RenderLatestAsync();
    }

    /// <summary>At most one preview is rendered at a time. While it runs, only the latest draft is queued.</summary>
    private async Task RenderLatestAsync()
    {
        _rendering = true;
        try
        {
            while (_pendingPreview is { } request)
            {
                _pendingPreview = null;
                var image = await Task.Run(() => CoastImage(request.Size, request.Drawing));
                if (map.LandPreview is not { } current || request.Session != _previewSession) continue;
                // A finished outline stays shown until a coast that includes it is drawn.
                bool keepFinished = _trace is null && request.Id < _finishedTraceRequest;
                if (_trace is null && !keepFinished) _finishedTraceRequest = int.MaxValue;
                map.LandPreview = current with { Coast = image, Trace = _trace ?? (keepFinished ? current.Trace : null) };
            }
        }
        catch (Exception ex)
        {
            App.LogError(ex);
            if (_history is not null) vm.Report("Could not preview the coast.", MessageKind.Warning);
        }
        finally
        {
            _rendering = false;
        }
    }

    private static uint AverageCoastColours(uint a, uint b, uint c, uint d)
    {
        const uint redBlue = 0xFF00FF, green = 0x00FF00;
        uint rb = ((a & redBlue) + (b & redBlue) + (c & redBlue) + (d & redBlue) + 0x020002) >> 2;
        uint g = ((a & green) + (b & green) + (c & green) + (d & green) + 0x000200) >> 2;
        return (rb & redBlue) | (g & green);
    }

    private static BitmapSource CoastImage(int size, LandDrawing drawing)
    {
        var field = LandShapes.Build(size, new LandShape { Kind = LandShapeKind.Drawn, Drawing = drawing })!;
        int w = field.Width * 4;
        float spacing = (float)size / w;
        float quarter = spacing / 4;
        var pixels = new uint[w * w];
        for (int row = 0; row < w; row++)
        {
            float z = size - (row + 0.5f) * spacing;
            for (int col = 0; col < w; col++)
            {
                float x = (col + 0.5f) * spacing;
                float d = field.Sample(x, z);
                // Sample the four quadrant centres within a pixel of the near-shore stops.
                uint colour = Math.Abs(d + 32) < spacing || Math.Abs(d + 4) < spacing || Math.Abs(d - 3) < spacing
                    || Math.Abs(d - 20) < spacing || Math.Abs(d - 30) < spacing
                    ? AverageCoastColours(CoastColours.AtDistance(field.Sample(x - quarter, z - quarter)),
                        CoastColours.AtDistance(field.Sample(x + quarter, z - quarter)),
                        CoastColours.AtDistance(field.Sample(x - quarter, z + quarter)),
                        CoastColours.AtDistance(field.Sample(x + quarter, z + quarter)))
                    : CoastColours.AtDistance(d);
                pixels[col + row * w] = colour;
            }
        }
        var bitmap = BitmapSource.Create(w, w, 96, 96, PixelFormats.Bgr32, null, pixels, w * 4);
        bitmap.Freeze();
        return bitmap;
    }
}
