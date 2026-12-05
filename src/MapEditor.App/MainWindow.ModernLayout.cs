using System.Windows;

namespace MapEditor.App;

public partial class MainWindow
{
    /// <summary>Turns the side panel's tabs into the Modern theme's activity bar and side bar. Flat never comes here.</summary>
    private void UseModernLayout()
    {
        _vm.IsModernTheme = true;
        UseModernTitleBar();
        SidePanel.SetBinding(WidthProperty, nameof(MainViewModel.SideBarOuterWidth));
        SidePanelClose.Visibility = Visibility.Collapsed;
        SideTabs.Margin = new Thickness(0);
        SideTabs.Style = (Style)FindResource("ModernSideTabs");
        SidePanelEdge.Template = (System.Windows.Controls.ControlTemplate)FindResource("ModernSash");
        SidePanelEdge.Width = 9;

        // The ribbon becomes one row of named tools. Its palette and brush rail move to the tool options row.
        var toolGroup = (Style)FindResource("ModernToolGroup");
        foreach (var group in new[] { NavigateGroup, TerrainGroup, PaintGroup, BuildGroup }) group.Style = toolGroup;
        PaletteGroup.Visibility = Visibility.Collapsed;
        PaletteDivider.Visibility = Visibility.Collapsed;
        BuildDivider.Visibility = Visibility.Collapsed;
        LayersDivider.Visibility = Visibility.Collapsed;

        // Layers and the world's actions become bordered buttons at the right of the toolbar.
        RibbonTools.Children.Remove(LayersGroup);
        RibbonTools.Children.Remove(WorldGroup);
        var actions = new System.Windows.Controls.StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };
        System.Windows.Controls.DockPanel.SetDock(actions, System.Windows.Controls.Dock.Right);
        actions.Children.Add(LayersGroup);
        actions.Children.Add(WorldGroup);
        RibbonDock.Children.Insert(1, actions);
        // The options toggle lines up with the buttons, with a gap after Package.
        ToolOptionsToggle.VerticalAlignment = VerticalAlignment.Center;
        ToolOptionsToggle.Margin = new Thickness(8, 0, 0, 0);
        ToolOptionsToggle.Width = 30;
        ToolOptionsToggle.Height = 30;
        var action = (Style)FindResource("ModernAction");
        UseModernAction(LayersButton, action, Icons.Layers, "Layers", dropDown: true);
        UseModernAction(GenerateAction, action, Icons.Generate, "Generate");
        UseModernAction(ValidateAction, action, Icons.Validate, "Validate");
        UseModernAction(ExportAction, (Style)FindResource("ModernExportAction"), Icons.Export, "Export");
        UseModernAction(PackageAction, action, Icons.Package, "Package");

        LeftRail.Visibility = Visibility.Collapsed;
        ToolHintLines.Visibility = Visibility.Collapsed;
        System.Windows.Data.BindingOperations.ClearBinding(ToolHintLine, VisibilityProperty);
        ToolHintLine.Visibility = Visibility.Collapsed;

        System.Windows.Media.Geometry[] icons = [Icons.Prefab, Icons.ActivityPlaced, Icons.ActivityIssues, Icons.ActivityWorld, Icons.Generate, Icons.ActivityHistory];
        for (int i = 0; i < icons.Length; i++)
        {
            var item = (System.Windows.Controls.TabItem)SideTabs.Items[i];
            string name = ((string)item.Header).Replace("_", "");
            item.Tag = icons[i];
            if (i == MainViewModel.IssuesTab)
            {
                item.Uid = "IssuesView";
                item.SetBinding(System.Windows.Automation.AutomationProperties.HelpTextProperty, nameof(MainViewModel.IssuesText));
            }
            ReserveScrollBarRoom(item.Content);
            item.ToolTip = name;
            System.Windows.Automation.AutomationProperties.SetName(item, name);
        }

        UseModernStages(((System.Windows.Controls.TabItem)SideTabs.Items[MainViewModel.GenerateTab]).Content);
        _vm.Issues.CollectionChanged += (_, _) => _vm.RefreshIssueCounts();

        // Alt+G or the arrow keys pick a view while the side bar is closed: show it.
        SideTabs.SelectionChanged += (_, e) =>
        {
            if (IsLoaded && ReferenceEquals(e.OriginalSource, SideTabs)) _vm.ShowSidePanel = true;
        };
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.SideBarOnRight) or nameof(MainViewModel.SidePanelVisible)) PlaceSideBar();
        };
        PlaceSideBar();
    }

    /// <summary>Gives each Generate stage a Modern row with its number, name, status and completion badge.</summary>
    private void UseModernStages(object? node)
    {
        if (node is System.Windows.Controls.Expander { Header: System.Windows.Controls.StackPanel header } stage
            && header.Children.Count == 2 && header.Children[1] is System.Windows.Controls.TextBlock status
            && header.Children[0] is System.Windows.Controls.WrapPanel { Children.Count: 2 } row
            && row.Children[0] is System.Windows.Controls.TextBlock title && row.Children[1] is System.Windows.Controls.Border done)
        {
            string[] name = title.Text.Split("  ", 2);
            var doneBinding = System.Windows.Data.BindingOperations.GetBinding(done, VisibilityProperty);
            string stagePath = doneBinding.Path.Path[..^"Done".Length];
            header.Children.Remove(status);
            row.Children.Remove(done);
            done.Margin = new Thickness(8, 0, 0, 0);
            done.VerticalAlignment = VerticalAlignment.Top;

            var number = new System.Windows.Controls.Border
            {
                Style = (Style)FindResource("ModernStageNumber"),
                Child = new System.Windows.Controls.TextBlock
                {
                    Text = name[0], FontSize = 12, FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
            var words = new System.Windows.Controls.StackPanel();
            words.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = name[^1], FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
            });
            words.Children.Add(status);

            var line = new System.Windows.Controls.DockPanel();
            System.Windows.Controls.DockPanel.SetDock(number, System.Windows.Controls.Dock.Left);
            System.Windows.Controls.DockPanel.SetDock(done, System.Windows.Controls.Dock.Right);
            line.Children.Add(number);
            line.Children.Add(done);
            foreach (var (label, suffix) in new[] { ("Not run", "NotRun"), ("Nothing placed", "NothingPlaced") })
            {
                var pill = new System.Windows.Controls.Border
                {
                    Style = (Style)FindResource("ModernNotRunPill"),
                    Child = new System.Windows.Controls.TextBlock { Text = label },
                };
                pill.SetBinding(VisibilityProperty, new System.Windows.Data.Binding(stagePath + suffix) { Converter = doneBinding.Converter });
                System.Windows.Controls.DockPanel.SetDock(pill, System.Windows.Controls.Dock.Right);
                line.Children.Add(pill);
            }
            line.Children.Add(words);

            stage.Header = line;
            stage.Margin = new Thickness(0, name[0] == "1" ? 12 : 0, 0, 0);
            stage.Style = (Style)FindResource("ModernStageExpander");
            return;
        }
        if (node is DependencyObject parent)
            foreach (object child in LogicalTreeHelper.GetChildren(parent)) UseModernStages(child);
    }

    /// <summary>Scroll bars are drawn over a view's content, so keeps its buttons and text clear of them.</summary>
    private static void ReserveScrollBarRoom(object? node)
    {
        const double room = 14;
        if (node is System.Windows.Controls.ListBox list)
        {
            list.Padding = new Thickness(list.Padding.Left, list.Padding.Top, room, list.Padding.Bottom);
            return;
        }
        if (node is System.Windows.Controls.ScrollViewer { Content: FrameworkElement content })
            content.Margin = new Thickness(content.Margin.Left, content.Margin.Top, room, content.Margin.Bottom);
        if (node is DependencyObject parent)
            foreach (object child in LogicalTreeHelper.GetChildren(parent)) ReserveScrollBarRoom(child);
    }

    /// <summary>Draws the Modern title bar in the window's own area, with the menus in it.</summary>
    private void UseModernTitleBar()
    {
        var chrome = new System.Windows.Shell.WindowChrome
        {
            CaptionHeight = 36,
            ResizeBorderThickness = SystemParameters.WindowResizeBorderThickness,
            GlassFrameThickness = new Thickness(0, 0, 0, 1),
            UseAeroCaptionButtons = false,
        };
        System.Windows.Shell.WindowChrome.SetWindowChrome(this, chrome);

        // A slim title row: the menus and quick-access buttons fit inside the window buttons' height.
        MenuRow.Margin = new Thickness(4, 0, 4, 0);
        // The theme's menu items are taller than their text needs: let them overlap the row's edges.
        MainMenu.Margin = new Thickness(0, -7, 0, -7);

        // The whole title row drags the window, also the part a maximized window pushes down.
        void FitCaption() => chrome.CaptionHeight = TitleRow.ActualHeight + RootDock.Margin.Top;
        TitleRow.SizeChanged += (_, _) => FitCaption();
        StateChanged += (_, _) => FitCaption();
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(MenuRow, true);
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(WindowControls, true);
        StateChanged += (_, _) => ShowWindowState();
        ShowWindowState();
        SourceInitialized += (_, _) =>
            System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(this).Handle)?.AddHook(TitleBarHook);
    }

    /// <summary>A maximized window reaches past the screen's edges by its frame, so keeps the content on screen.</summary>
    private void ShowWindowState()
    {
        bool maximized = WindowState == WindowState.Maximized;
        RootDock.Margin = maximized ? SystemParameters.WindowResizeBorderThickness : new Thickness(0);
        MaximizeGlyph.Text = maximized ? "\uE923" : "\uE922";
        MaximizeButton.ToolTip = maximized ? "Restore" : "Maximize";
        System.Windows.Automation.AutomationProperties.SetName(MaximizeButton, maximized ? "Restore" : "Maximize");
    }

    /// <summary>Tells Windows where the maximize button is, so that hovering it shows the Windows 11 snap layouts.</summary>
    private nint TitleBarHook(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        const int hitTest = 0x84, buttonDown = 0xA1, buttonUp = 0xA2, mouseLeave = 0x2A2, maximizeArea = 9;
        switch (message)
        {
            // While a light or dark change applies the window's style again, the button can be off the window for a moment.
            case hitTest when PresentationSource.FromVisual(MaximizeButton) is null:
                break;
            case hitTest:
                var point = MaximizeButton.PointFromScreen(new Point((short)(lParam & 0xFFFF), (short)(lParam >> 16 & 0xFFFF)));
                bool over = MaximizeButton.IsVisible && point.X >= 0 && point.Y >= 0
                    && point.X < MaximizeButton.ActualWidth && point.Y < MaximizeButton.ActualHeight;
                MaximizeButton.Tag = over ? "Hover" : null;
                if (!over) break;
                handled = true;
                return maximizeArea;
            case buttonDown when wParam == maximizeArea:
                handled = true;
                break;
            case buttonUp when wParam == maximizeArea:
                handled = true;
                ToggleMaximized();
                break;
            case mouseLeave:
                MaximizeButton.Tag = null;
                break;
        }
        return 0;
    }

    private void ToggleMaximized()
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }

    private void WindowMinimize_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    private void WindowMaximize_Click(object sender, RoutedEventArgs e) => ToggleMaximized();

    private void WindowClose_Click(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);

    private void LayoutPopup_Closed(object? sender, EventArgs e) => LayoutButton.IsChecked = false;

    /// <summary>Gives a toolbar button the Modern look: a small icon with its word beside it.</summary>
    private void UseModernAction(System.Windows.Controls.Primitives.ButtonBase button, Style style, System.Windows.Media.Geometry icon, string text, bool dropDown = false)
    {
        var iconStyle = (Style)FindResource("IconPath");
        var content = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        content.Children.Add(new System.Windows.Shapes.Path { Data = icon, Style = iconStyle, Width = 16, Height = 16 });
        var word = new System.Windows.Controls.TextBlock { Text = text, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        word.SetBinding(VisibilityProperty, new System.Windows.Data.Binding(nameof(MainViewModel.ActionTextShown))
        {
            Converter = (System.Windows.Data.IValueConverter)FindResource("BoolToVisibility"),
        });
        content.Children.Add(word);
        if (dropDown)
            content.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Icons.ChevronDown, Style = iconStyle, Width = 12, Height = 12, Margin = new Thickness(6, 0, 0, 0),
            });
        button.Style = style;
        button.Content = content;
    }

    /// <summary>Puts the Modern theme's side bar on its chosen side, outside the brush rail.</summary>
    private void PlaceSideBar()
    {
        bool right = _vm.SideBarOnRight;
        var side = right ? System.Windows.Controls.Dock.Right : System.Windows.Controls.Dock.Left;
        // Moving the panel reloads its contents, so only move it when the side changes.
        if (System.Windows.Controls.DockPanel.GetDock(SidePanel) != side)
        {
            RootDock.Children.Remove(SidePanel);
            int rail = RootDock.Children.IndexOf(LeftRail);
            RootDock.Children.Insert(right ? rail + 1 : rail, SidePanel);
            System.Windows.Controls.DockPanel.SetDock(SidePanel, side);
        }
        SideTabs.TabStripPlacement = side;
        SidePanelEdge.HorizontalAlignment = right ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        SidePanelEdge.Visibility = _vm.SidePanelVisible ? Visibility.Visible : Visibility.Collapsed;
        double line = _vm.SidePanelVisible ? 1 : 0;
        SidePanel.BorderThickness = right ? new Thickness(line, 0, 0, 0) : new Thickness(0, 0, line, 0);
    }
}
