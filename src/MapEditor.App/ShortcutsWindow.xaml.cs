using System.Windows;
using System.Windows.Input;

namespace MapEditor.App;

/// <summary>Help > Keyboard Shortcuts (F1): a reference window that can stay open beside the map.</summary>
public partial class ShortcutsWindow : Window
{
    // Below this width the two columns squeeze the action text next to wide key groups (Ctrl+C / Ctrl+V).
    private const double TwoColumnWidth = 680;
    private const double HeaderRowWeight = 1.5;

    public sealed record Shortcut(string[] Keys, string Action);

    public sealed record Group(string Title, IReadOnlyList<Shortcut> Items)
    {
        public string Heading { get; } = Title.ToUpperInvariant();
        public IReadOnlyList<ShortcutRow> Rows { get; } = Items.Select((item, index) =>
            new ShortcutRow(item.Action, GetKeyParts(item.Keys).ToList(), index > 0)).ToList();
    }

    public sealed record ShortcutRow(string Action, IReadOnlyList<KeyPart> KeyParts, bool HasDivider);

    public sealed record KeyPart(string Text, bool IsSeparator = false);

    private readonly Group[] _groups;
    private int _columnCount;

    public ShortcutsWindow(IEnumerable<ToolItem> tools)
    {
        _groups = new Group[]
        {
            new("Tools", tools.Select(t => new Shortcut([t.Shortcut], t.Label)).ToList()),
            new("Brushes",
            [
                new(["[", "]"], "Smaller / larger"),
                new(["Q", "E"], "Turn (square brush, stamp, prefab, spawn)"),
                new(["Ctrl+click"], "Sample height or water level"),
                new(["Shift+drag"], "Erase (roads, radiation)"),
            ]),
            new("Snapping",
            [
                new(["Alt+click"], "Place a road point, POI, trader or street tile without snapping"),
                new(["Alt+drag"], "Draw a town off the shared street-tile grid"),
            ]),
            new("Prefabs",
            [
                new(["Ctrl+C", "Ctrl+V"], "Copy the selection / paste (Select and Multi-select)"),
                new(["Del"], "Delete the selection"),
                new(["PgUp", "PgDn"], "Raise or lower one block"),
                new(["Esc"], "Cancel what the tool is doing; again to go back to Select; in Select, deselect"),
            ]),
            new("View",
            [
                new(["Wheel", "+", "-"], "Zoom"),
                new(["Home"], "Fit to window"),
                new(["Ctrl+M"], "Show or hide the messages"),
                new(["Ctrl+,"], "Open Settings"),
                new(["Right drag"], "Pan with any tool"),
                new(["Right-click"], "Map menu: copy a teleport command"),
            ]),
            new("Game Link (enable shortcuts in Issues)",
            [
                new(["Ctrl+Alt+Left"], "Teleport to the previous stop"),
                new(["Ctrl+Alt+Right"], "Teleport to the next stop"),
                new(["Shift+Esc"], "Stop a group of pictures or a wait for the game (always on)"),
            ]),
            new("File",
            [
                new(["Ctrl+N"], "New world"),
                new(["Ctrl+O"], "Open"),
                new(["Ctrl+S"], "Save"),
                new(["Ctrl+Shift+S"], "Save project as"),
                new(["Ctrl+E"], "Export world"),
                new(["Ctrl+W"], "Close"),
                new(["F7"], "Validate"),
                new(["Ctrl+F"], "Search prefabs (or the Placed list, if it's open)"),
                new(["Ctrl+Z", "Ctrl+Y"], "Undo / redo"),
                new(["F1"], "This list"),
            ]),
        };
        InitializeComponent();
    }

    private static IEnumerable<KeyPart> GetKeyParts(string[] keys)
    {
        for (int index = 0; index < keys.Length; index++)
        {
            if (index > 0)
                yield return new KeyPart("/", IsSeparator: true);

            string key = keys[index];
            // A "+" key stays one cap, also at the end of a combination ("Ctrl++").
            string[] parts = key == "+" ? [key]
                : key.EndsWith("++") ? [.. key[..^2].Split('+'), "+"]
                : key.Split('+');
            foreach (string part in parts)
                yield return new KeyPart(part);
        }
    }

    private void OnScrollViewerSizeChanged(object sender, SizeChangedEventArgs e)
    {
        int columnCount = e.NewSize.Width < TwoColumnWidth ? 1 : 2;
        if (columnCount == _columnCount)
            return;

        _columnCount = columnCount;
        bool twoColumns = columnCount == 2;
        ColumnGap.Width = new GridLength(twoColumns ? 20 : 0);
        RightColumn.Width = twoColumns ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        if (!twoColumns)
        {
            LeftGroups.ItemsSource = _groups;
            RightGroups.ItemsSource = null;
            return;
        }

        var columns = new[] { new List<Group>(), new List<Group>() };
        var rowWeights = new double[columns.Length];
        foreach (Group group in _groups)
        {
            int column = rowWeights[0] <= rowWeights[1] ? 0 : 1;
            columns[column].Add(group);
            rowWeights[column] += group.Items.Count + HeaderRowWeight;
        }

        LeftGroups.ItemsSource = columns[0];
        RightGroups.ItemsSource = columns[1];
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key is Key.Escape or Key.F1)
        {
            Close();
            e.Handled = true;
        }
    }
}
