namespace MapEditor.Core.Validate;

public static class TourStepper
{
    /// <summary>Finds the next available destination. With no selection, only Next has a row.</summary>
    public static TourStop? AdjacentStop(IReadOnlyList<TourStop> stops, int selectedIndex, bool next)
    {
        var selected = selectedIndex >= 0 ? stops[selectedIndex] : null;
        (int X, int Z)? selectedCell = selected is null ? null : (selected.StandingCell.X, selected.StandingCell.Z);
        int direction = next ? 1 : -1;
        for (int i = selectedIndex + direction; i >= 0 && i < stops.Count; i += direction)
        {
            var stop = stops[i];
            var (x, z, _) = stop.StandingCell;
            if (stop.CanTeleport && (x, z) != selectedCell)
                return stop;
        }
        return null;
    }
}
