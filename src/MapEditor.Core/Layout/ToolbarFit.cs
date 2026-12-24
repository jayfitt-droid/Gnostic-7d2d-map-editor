namespace MapEditor.Core.Layout;

/// <summary>How much the Modern toolbar shows, widest first.</summary>
public enum ToolbarStep
{
    /// <summary>The tool names and the words on the action buttons.</summary>
    AllWords,

    /// <summary>The tool names only.</summary>
    ToolNames,

    /// <summary>The words on the action buttons only: for a window that is too short for the tool names.</summary>
    ActionWords,

    /// <summary>Icons only.</summary>
    Icons,

    /// <summary>The same icons with less space around them.</summary>
    TightIcons,
}

/// <summary>Picks what the Modern toolbar shows, from the widths (DIPs) that its content needs (#861).</summary>
public static class ToolbarFit
{
    /// <summary>
    /// The widest allowed step that fits in <paramref name="available"/>, or <see cref="ToolbarStep.TightIcons"/> when none does.
    /// </summary>
    /// <param name="needed">The width each step needs.</param>
    /// <param name="toolNames">Whether the tool names may show.</param>
    /// <param name="actionWords">Whether the words on the action buttons may show.</param>
    public static ToolbarStep Pick(double available, IReadOnlyDictionary<ToolbarStep, double> needed, bool toolNames, bool actionWords)
    {
        ToolbarStep[] steps = (toolNames, actionWords) switch
        {
            (true, true) => [ToolbarStep.AllWords, ToolbarStep.ToolNames, ToolbarStep.Icons],
            (true, false) => [ToolbarStep.ToolNames, ToolbarStep.Icons],
            (false, true) => [ToolbarStep.ActionWords, ToolbarStep.Icons],
            _ => [ToolbarStep.Icons],
        };
        foreach (var step in steps)
            if (needed[step] <= available) return step;
        return ToolbarStep.TightIcons;
    }
}
