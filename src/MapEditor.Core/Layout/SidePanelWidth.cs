namespace MapEditor.Core.Layout;

/// <summary>Keeps the user's preferred side panel width (DIPs) while a narrow layout shows a smaller width.</summary>
public static class SidePanelWidth
{
    public const double Default = 400, Min = 320, Max = 900;

    /// <summary>The width to leave for the map.</summary>
    public const double MapRoom = 300;

    /// <summary>The widest the panel can be after the rail or activity bar. The panel keeps its minimum width.</summary>
    public static double Largest(double layoutWidth) => Math.Clamp(layoutWidth - MapRoom, Min, Max);

    public static double Shown(double preferred, double layoutWidth) => Math.Clamp(preferred, Min, Largest(layoutWidth));

    /// <summary>Starts from the shown width. A positive change widens the panel.</summary>
    public static double Dragged(double preferred, double change, double layoutWidth)
    {
        double shown = Shown(preferred, layoutWidth);
        double next = Math.Clamp(shown + change, Min, Largest(layoutWidth));
        return next == shown ? preferred : next;
    }
}
