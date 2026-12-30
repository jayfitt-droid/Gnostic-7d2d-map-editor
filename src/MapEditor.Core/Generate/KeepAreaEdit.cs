using MapEditor.Core.Edit;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Generate;

/// <summary>
/// Draws, moves and resizes Keep areas on whole cells, so what the map shows is what stays (#1006). An area that doesn't change comes
/// back as it was.
/// </summary>
public static class KeepAreaEdit
{
    /// <summary>A rectangle between two points, or null if it covers no cell.</summary>
    public static KeepArea? Rectangle(LandPoint from, LandPoint to, int worldSize, int cell)
    {
        var (a, b) = (Snap(from, worldSize, cell), Snap(to, worldSize, cell));
        var box = new GridRect(Math.Min(a.X, b.X), Math.Min(a.Z, b.Z), Math.Max(a.X, b.X), Math.Max(a.Z, b.Z));
        return box.IsEmpty ? null : KeepArea.Box(box);
    }

    /// <summary>The area inside a traced line, with its points thinned out, or null if it covers no cell.</summary>
    public static KeepArea? Outline(IEnumerable<LandPoint> trace, int worldSize, int cell)
    {
        var area = KeepArea.Outline(LandStroke.Thin(trace, worldSize));
        return area.Spans(worldSize, cell).Any() ? area : null;
    }

    /// <summary>Moves an area by whole cells, as far as all of it stays on the map.</summary>
    public static KeepArea Move(KeepArea area, int byX, int byZ, int worldSize, int cell)
    {
        if (area.Points.Count == 0) return area;
        int x = Fit(byX, area.Points.Min(p => p.X), area.Points.Max(p => p.X)), z = Fit(byZ, area.Points.Min(p => p.Z), area.Points.Max(p => p.Z));
        return x == 0 && z == 0 ? area : new(area.Id, area.IsBox, [.. area.Points.Select(p => new LandPoint(p.X + x, p.Z + z))]);

        int Fit(int by, int low, int high) => Math.Clamp((int)Math.Round((double)by / cell), -(low / cell), (worldSize - high) / cell) * cell;
    }

    /// <summary>
    /// Moves sides of a rectangle by whole cells. It keeps at least one cell and stays on the map, and no side passes the other one.
    /// </summary>
    /// <param name="sideX">-1 to move the west side, 1 for the east side, 0 for neither.</param>
    /// <param name="sideZ">-1 to move the south side, 1 for the north side, 0 for neither.</param>
    public static KeepArea Resize(KeepArea area, int sideX, int sideZ, int byX, int byZ, int worldSize, int cell)
    {
        if (!area.IsBox) return area;
        var old = new KeepAreaShape(area, worldSize, cell).Bounds;
        if (old.IsEmpty) return area;
        var (x0, x1) = Side(old.X0, old.X1, sideX, byX);
        var (z0, z1) = Side(old.Z0, old.Z1, sideZ, byZ);
        return new GridRect(x0, z0, x1, z1) == old ? area : new(area.Id, true, [new(x0, z0), new(x1, z1)]);

        (int, int) Side(int low, int high, int side, int by) => side switch
        {
            < 0 => (Math.Clamp(Round(low + by, cell), 0, high - cell), high),
            > 0 => (low, Math.Clamp(Round(high + by, cell), low + cell, worldSize)),
            _ => (low, high),
        };
    }

    private static LandPoint Snap(LandPoint p, int worldSize, int cell) => new LandPoint(Round(p.X, cell), Round(p.Z, cell)).Clamp(worldSize);

    private static int Round(int metres, int cell) => (int)Math.Round((double)metres / cell, MidpointRounding.AwayFromZero) * cell;
}
