namespace MapEditor.Core.Shortcuts;

public enum ShortcutCategory { Tools, Brushes, Snapping, Prefabs, View, GameLink, File }

/// <summary>An action and its key combinations, for example "Ctrl+Z" and "Ctrl+Y". Any one of them does the action.</summary>
public sealed record Shortcut(string Action, params string[] Keys)
{
    /// <summary>The names of the keys in each combination.</summary>
    public IReadOnlyList<IReadOnlyList<string>> Combinations { get; } = Keys.Select(SplitKeys).ToArray();

    /// <summary>Splits a combination at each "+". A "+" key stays a key, also at the end ("Ctrl++").</summary>
    internal static IReadOnlyList<string> SplitKeys(string combination) =>
        combination == "+" ? ["+"]
        : combination.EndsWith("++", StringComparison.Ordinal) ? [.. combination[..^2].Split('+'), "+"]
        : combination.Split('+');
}

public sealed record ShortcutGroup(ShortcutCategory Category, IReadOnlyList<Shortcut> Shortcuts, string Note = "")
{
    public string Title => ShortcutCatalogue.Title(Category);
}

/// <summary>The shortcuts that the Keyboard Shortcuts window lists.</summary>
public static class ShortcutCatalogue
{
    public static string Title(ShortcutCategory category) =>
        category == ShortcutCategory.GameLink ? "Game Link" : category.ToString();

    public static IReadOnlyList<ShortcutGroup> Create(IEnumerable<Shortcut> tools) =>
    [
        new(ShortcutCategory.Tools, tools.ToArray()),
        new(ShortcutCategory.Brushes,
        [
            new("Smaller / larger brush", "[", "]"),
            new("Rotate square brush, stamp, prefab or spawn", "Q", "E"),
            new("Sample height or water level", "Ctrl+Click"),
            new("Erase roads or radiation", "Shift+Drag"),
        ]),
        new(ShortcutCategory.Snapping,
        [
            new("Place a road point, POI, trader or street tile without snapping", "Alt+Click"),
            new("Draw a town off the shared street-tile grid", "Alt+Drag"),
        ]),
        new(ShortcutCategory.Prefabs,
        [
            new("Copy / paste in Select or Multi-select", "Ctrl+C", "Ctrl+V"),
            new("Delete selection", "Del"),
            new("Raise / lower one block", "PgUp", "PgDn"),
            new("Cancel the current action. Press again to return to Select. In Select, deselect.", "Esc"),
        ]),
        new(ShortcutCategory.View,
        [
            new("Zoom", "Wheel", "+", "-"),
            new("Fit to window", "Home"),
            new("Show or hide messages", "Ctrl+M"),
            new("Open Settings", "Ctrl+,"),
            new("Pan with any tool", "Right-drag"),
            new("Map menu \u00b7 Copy a teleport command", "Right-click"),
        ]),
        new(ShortcutCategory.GameLink,
        [
            new("Teleport to previous stop", "Ctrl+Alt+Left"),
            new("Teleport to next stop", "Ctrl+Alt+Right"),
            new("Stop a group of pictures or a wait for the game (always on)", "Shift+Esc"),
        ], "Enable teleport shortcuts in Issues"),
        new(ShortcutCategory.File,
        [
            new("New world", "Ctrl+N"),
            new("Open", "Ctrl+O"),
            new("Save", "Ctrl+S"),
            new("Save project as", "Ctrl+Shift+S"),
            new("Export world", "Ctrl+E"),
            new("Close", "Ctrl+W"),
            new("Validate", "F7"),
            new("Search prefabs or the open Placed list", "Ctrl+F"),
            new("Undo / redo", "Ctrl+Z", "Ctrl+Y"),
            new("Keyboard shortcuts", "F1"),
        ]),
    ];
}
