namespace MapEditor.Core.Layout;

/// <summary>Whether a list inside a scrolling panel takes a turn of the mouse wheel, or the panel does (#774).</summary>
public static class ListWheel
{
    /// <param name="offset">How far the list is scrolled.</param>
    /// <param name="scrollable">How far it can scroll in all; 0 when every row shows.</param>
    /// <param name="delta">The turn of the wheel: positive is up.</param>
    public static bool ListTakes(double offset, double scrollable, int delta) =>
        delta > 0 ? offset > 0.5 : delta < 0 && offset < scrollable - 0.5;
}
