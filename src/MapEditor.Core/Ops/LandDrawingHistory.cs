using MapEditor.Core.Edit;

namespace MapEditor.Core.Ops;

/// <summary>Works on a copy of the drawing, with undo steps that never reach the world's history.</summary>
public sealed class LandDrawingHistory
{
    private readonly LandDrawing _drawing;
    private readonly UndoStack _undo = new();

    public LandDrawingHistory(LandDrawing? drawing)
    {
        _drawing = drawing?.Clone() ?? new();
        Boxes = _drawing.Boxes.AsReadOnly();
    }

    public IReadOnlyList<LandBox> Boxes { get; }
    public string? UndoName => _undo.UndoName;
    public string? RedoName => _undo.RedoName;
    public int NextOrder => 1 + _drawing.Boxes.Select(box => box.Order)
        .Concat(_drawing.Strokes.Select(stroke => stroke.Order))
        .Concat(_drawing.Masks.Select(mask => mask.Order)).DefaultIfEmpty().Max();

    public LandDrawing Snapshot() => _drawing.Clone();

    public void Add(LandBox box) => Change("draw box", () => _drawing.Boxes.Add(box with { Order = NextOrder }));

    /// <summary>Adds a traced mask as one undo step.</summary>
    public void AddMask(LandMask mask) =>
        Change("trace picture", () => _drawing.Masks.Add(mask with { Order = NextOrder }));

    public void AddStroke(LandStroke stroke) =>
        Change(stroke.Radius > 0
                ? (stroke.CutsWater ? "erase land" : "brush land")
                : (stroke.CutsWater ? "cut outline" : "draw outline"),
            () => _drawing.Strokes.Add(stroke with { Order = NextOrder }));

    public bool Replace(int index, LandBox box, string name)
    {
        box = box with { Order = _drawing.Boxes[index].Order };
        if (_drawing.Boxes[index] == box) return false;
        Change(name, () => _drawing.Boxes[index] = box);
        return true;
    }

    public void Delete(int index) => Change("delete box", () => _drawing.Boxes.RemoveAt(index));

    public bool Undo() => _undo.Undo() is not null;
    public bool Redo() => _undo.Redo() is not null;

    private void Change(string name, Action change)
    {
        var session = new EditSession(name);
        session.TouchList(_drawing.Boxes, box => box, GridRect.Empty); // Boxes are immutable.
        session.TouchList(_drawing.Strokes, stroke => stroke, GridRect.Empty);
        session.TouchList(_drawing.Masks, mask => mask, GridRect.Empty);
        change();
        _undo.Push(session);
    }
}
