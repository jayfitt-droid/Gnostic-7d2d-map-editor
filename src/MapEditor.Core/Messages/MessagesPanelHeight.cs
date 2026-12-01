namespace MapEditor.Core.Messages;

/// <summary>
/// The heights (DIPs) of the Messages panel under the map (#225). The user drags the panel to a preferred height; a
/// short window shows it lower, so the map keeps its room, and gives the preferred height back when it grows (#394).
/// </summary>
public static class MessagesPanelHeight
{
    public const double Default = 160, Min = 60, Max = 600;

    /// <summary>The window height the panel leaves for the map and the rows above and below it.</summary>
    public const double WindowRoom = 400;

    /// <summary>The tallest the panel can be in a window <paramref name="windowHeight"/> high; never below <see cref="Min"/>.</summary>
    public static double Largest(double windowHeight) => Math.Clamp(windowHeight - WindowRoom, Min, Max);

    /// <summary>The height the panel shows at the <paramref name="preferred"/> height in a window <paramref name="windowHeight"/> high.</summary>
    public static double Shown(double preferred, double windowHeight) => Math.Clamp(preferred, Min, Largest(windowHeight));

    /// <summary>
    /// The preferred height after the top edge moves down by <paramref name="change"/>. The drag starts from the height
    /// the panel shows and stays within <see cref="Largest"/>. A drag that leaves the panel where it is keeps
    /// <paramref name="preferred"/>, so a tug on a panel that a short window holds lower doesn't lose it.
    /// </summary>
    public static double Dragged(double preferred, double change, double windowHeight)
    {
        double shown = Shown(preferred, windowHeight);
        double next = Math.Clamp(shown - change, Min, Largest(windowHeight));
        return next == shown ? preferred : next;
    }
}
