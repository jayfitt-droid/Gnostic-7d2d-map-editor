using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using MapEditor.Core.Layout;

namespace MapEditor.App;

public partial class MainWindow
{
    /// <summary>The width each step of the toolbar needs, or null until the toolbar is measured at this screen scale.</summary>
    private Dictionary<ToolbarStep, double>? _toolbarNeeds;

    /// <summary>Keeps the toolbar at the widest step that shows every tool whole.</summary>
    private void FitToolbarToWidth()
    {
        RibbonDock.SizeChanged += (_, e) =>
        {
            if (e.WidthChanged) FitToolbar();
        };
        // The toolbar shows again, or moves to a screen with another scale: its own width can stay the same.
        RibbonDock.IsVisibleChanged += (_, _) => FitToolbarSoon();
        DpiChanged += (_, _) =>
        {
            _toolbarNeeds = null;
            FitToolbarSoon();
        };
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.RibbonMode) or nameof(MainViewModel.WindowIsShort)) FitToolbar();
        };
    }

    /// <summary>Fits the toolbar after the layout pass, and measures it first if needed: some of its bindings connect only then.</summary>
    private void FitToolbarSoon() => Dispatcher.BeginInvoke(() =>
    {
        // With no world open the toolbar is collapsed and can't be measured: it is fitted when it shows.
        if (!RibbonDock.IsVisible || RibbonDock.ActualWidth == 0 || !_vm.IsCompactRibbon) return;
        _toolbarNeeds ??= MeasureToolbar();
        FitToolbar();
    }, DispatcherPriority.Loaded);

    private void FitToolbar()
    {
        // The two-row Flat ribbon fits with its regular spacing. Measure Flat only in compact mode.
        if (!_vm.IsCompactRibbon)
        {
            _vm.ToolbarStep = ToolbarStep.Icons;
            return;
        }

        if (_toolbarNeeds is null)
        {
            FitToolbarSoon();
            return;
        }
        bool modernAuto = _vm.IsModernTheme && _vm.RibbonAuto;
        _vm.ToolbarStep = _vm.IsModernTheme && _vm.RibbonFull
            ? ToolbarStep.AllWords
            : ToolbarFit.Pick(RibbonDock.ActualWidth, _toolbarNeeds,
                toolNames: modernAuto && !_vm.WindowIsShort, actionWords: modernAuto);
    }

    /// <summary>Puts the toolbar in each step in turn and measures its content with no width limit. The next layout pass undoes it.</summary>
    private Dictionary<ToolbarStep, double> MeasureToolbar()
    {
        var needs = new Dictionary<ToolbarStep, double>();
        ToolbarStep[] steps = _vm.IsModernTheme ? Enum.GetValues<ToolbarStep>() : [ToolbarStep.Icons, ToolbarStep.TightIcons];
        foreach (var step in steps)
        {
            _vm.ToolbarStep = step;
            // Measure skips a part that isn't marked, and a change deep inside doesn't mark the parts around it.
            InvalidateTree(RibbonDock);
            double width = 0;
            foreach (UIElement part in RibbonDock.Children)
            {
                part.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                width += part.DesiredSize.Width;
            }
            needs[step] = width;
        }
        InvalidateTree(RibbonDock);
        return needs;
    }

    private static void InvalidateTree(DependencyObject node)
    {
        (node as UIElement)?.InvalidateMeasure();
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) InvalidateTree(VisualTreeHelper.GetChild(node, i));
    }
}
