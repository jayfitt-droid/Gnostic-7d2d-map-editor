namespace MapEditor.Core.Shortcuts;

/// <summary>Where the keyboard focus is, for the plain keys that also act on the map.</summary>
public enum ShortcutFocus
{
    /// <summary>The map and controls that let these keys reach it, such as the toolbar, closed drop-downs and sliders.</summary>
    Map,
    /// <summary>An open menu or drop-down list.</summary>
    OpenMenu,
    MessagesPanel,
    /// <summary>A list in the side panel: the list, a row or a section heading.</summary>
    SidePanelList,
}

/// <summary>The kinds of plain keys that the focus can keep from the map.</summary>
public enum ShortcutKeyKind
{
    /// <summary>Tool letters, Q and E, the brackets, Delete, Esc, plus, minus and the rest.</summary>
    Other,
    /// <summary>F1 and F12, which act on the whole window.</summary>
    Window,
    /// <summary>Home goes to the top of a list, Page Up and Page Down scroll it, and Enter opens its row.</summary>
    ListKey,
}

public static class ShortcutFocusRules
{
    /// <summary>Whether the focused control gets a plain key, so that it doesn't act on the map (#393, #958).</summary>
    public static bool Keeps(this ShortcutFocus focus, ShortcutKeyKind key) => focus switch
    {
        ShortcutFocus.OpenMenu or ShortcutFocus.MessagesPanel => key != ShortcutKeyKind.Window,
        // The other keys still act on the map: Q and E turn a prefab just picked in its list, and Delete deletes the selected POI.
        ShortcutFocus.SidePanelList => key == ShortcutKeyKind.ListKey,
        _ => false,
    };
}
