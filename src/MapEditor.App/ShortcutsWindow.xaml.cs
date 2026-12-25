using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MapEditor.Core.Shortcuts;

namespace MapEditor.App;

/// <summary>Help > Keyboard Shortcuts (F1): a reference window that can stay open beside the map.</summary>
public partial class ShortcutsWindow : Window
{
    // Below this width the two columns squeeze the action text next to wide key groups (Ctrl+C / Ctrl+V).
    private const double TwoColumnWidth = 680;
    private const double SearchWidth = 260;
    private const double SearchGap = 16;

    public sealed record GroupView(string Title, string Note, Geometry Icon, IReadOnlyList<ShortcutRow> Rows);

    public sealed record ShortcutRow(string Action, IReadOnlyList<KeyPart> KeyParts, bool HasDivider);

    public sealed record KeyPart(string Text, bool IsSeparator = false);

    private readonly IReadOnlyList<ShortcutGroup> _groups;
    private IReadOnlyList<ShortcutGroup> _shown = [];
    private ShortcutCategory? _category;

    public ShortcutsWindow(bool isModernTheme, IEnumerable<ToolItem> tools)
    {
        _groups = ShortcutCatalogue.Create(tools.Select(tool => new Shortcut(tool.Label, tool.Shortcut)));
        DialogAppearance.SetIsModernTheme(this, isModernTheme);
        InitializeComponent();
        DialogMonitorFit.FitOnOpen(this);
        AllCategory.IsChecked = true;
        Loaded += (_, _) => SearchBox.Focus();
        // A maximized window reaches past the screen's edges by its frame.
        StateChanged += (_, _) => Root.Margin =
            WindowState == WindowState.Maximized ? SystemParameters.WindowResizeBorderThickness : new Thickness(0);
    }

    private void Category_Checked(object sender, RoutedEventArgs e)
    {
        _category = ((RadioButton)e.OriginalSource).Tag as ShortcutCategory?;
        FindShortcuts();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        bool empty = SearchBox.Text.Length == 0;
        ClearSearch.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        SearchPlaceholder.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        FindShortcuts();
    }

    private void FindShortcuts()
    {
        _shown = ShortcutSearch.Find(_groups, SearchBox.Text, _category);
        ShowGroups();
        ShortcutList.ScrollToTop();

        int count = _shown.Sum(group => group.Shortcuts.Count);
        NoResults.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        string place = _category is { } category ? $" in {ShortcutCatalogue.Title(category)}" : "";
        NoResults.Text = $"No shortcuts{place} match \"{SearchBox.Text.Trim()}\".";
        CountText.Text = count == 1 ? "1 shortcut" : $"{count} shortcuts";
        UIElementAutomationPeer.FromElement(CountText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void ShowGroups()
    {
        var left = _shown.Where(group => group.Category is ShortcutCategory.Tools or ShortcutCategory.File).ToList();
        var right = _shown.Except(left).ToList();
        // Groups that all belong to one side get the full width.
        bool twoColumns = ShortcutList.ActualWidth >= TwoColumnWidth && left.Count > 0 && right.Count > 0;

        ColumnGap.Width = new GridLength(twoColumns ? 28 : 0);
        RightColumn.Width = twoColumns ? new GridLength(1.25, GridUnitType.Star) : new GridLength(0);
        LeftGroups.ItemsSource = (twoColumns ? left : _shown).Select(View).ToList();
        RightGroups.ItemsSource = twoColumns ? right.Select(View).ToList() : null;
    }

    private static GroupView View(ShortcutGroup group) => new(group.Title, group.Note, GroupIcon(group.Category),
        group.Shortcuts.Select((shortcut, index) => new ShortcutRow(shortcut.Action, KeyParts(shortcut).ToList(), index > 0)).ToList());

    private static Geometry GroupIcon(ShortcutCategory category) => category switch
    {
        ShortcutCategory.Tools => Icons.Cursor,
        ShortcutCategory.Brushes => Icons.Brush,
        ShortcutCategory.Snapping => Icons.Snap,
        ShortcutCategory.Prefabs => Icons.Package,
        ShortcutCategory.View => Icons.Eye,
        ShortcutCategory.GameLink => Icons.GameLink,
        _ => Icons.Files,
    };

    private static IEnumerable<KeyPart> KeyParts(Shortcut shortcut)
    {
        for (int index = 0; index < shortcut.Combinations.Count; index++)
        {
            if (index > 0)
                yield return new KeyPart("/", IsSeparator: true);
            foreach (string key in shortcut.Combinations[index])
                yield return new KeyPart(key);
        }
    }

    private void ShortcutList_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.PreviousSize.Width >= TwoColumnWidth != e.NewSize.Width >= TwoColumnWidth)
            ShowGroups();
    }

    /// <summary>Puts the categories beside the search box when they fit on one line there, otherwise below it.</summary>
    private void SearchRow_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        double categories = Categories.Children.Cast<UIElement>().Sum(button => button.DesiredSize.Width);
        // One pixel of room for the rounding of the layout.
        bool beside = SearchWidth + SearchGap + categories + 1 <= e.NewSize.Width;
        SearchColumn.Width = beside ? new GridLength(SearchWidth) : new GridLength(1, GridUnitType.Star);
        CategoryColumn.Width = beside ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        Grid.SetColumn(Categories, beside ? 1 : 0);
        Grid.SetRow(Categories, beside ? 0 : 1);
        Categories.HorizontalAlignment = beside ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        Categories.Margin = beside ? new Thickness(SearchGap, 0, 0, 0) : new Thickness(0, 10, 0, 0);
    }

    private void ClearSearch_Click(object sender, RoutedEventArgs e) => EmptySearch();

    private void EmptySearch()
    {
        SearchBox.Clear();
        SearchBox.Focus();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled) return;
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
        else if (e.Key is Key.Escape or Key.F1)
        {
            e.Handled = true;
            // The F1 that opened the window can still be down, and so can the Esc that cleared the search.
            if (e.IsRepeat) return;
            if (e.Key == Key.Escape && SearchBox.Text.Length > 0) EmptySearch();
            else Close();
        }
    }
}
