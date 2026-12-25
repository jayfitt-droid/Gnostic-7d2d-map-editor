using System.Windows;
using System.Windows.Automation;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using MapEditor.Core.Layout;
using MapEditor.Core.Ops;

namespace MapEditor.App;

public partial class MainWindow
{
    private bool _mapCardPending;
    private ToolCard? _shownMapCard;

    /// <summary>Keeps the map card (#773) in step with the map's size, its overlays and the card's text.</summary>
    private void InitializeMapCard()
    {
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.MapCard) or nameof(MainViewModel.CardFacts)
                or nameof(MainViewModel.ShowMapCard) or nameof(MainViewModel.MapCardCollapsed)
                or nameof(MainViewModel.WorldMiniMapVisible))
                QueueMapCard();
            if (e.PropertyName == nameof(MainViewModel.SelectedTool)) ToolPanelScroll.ScrollToTop();
        };
        Map.SizeChanged += (_, _) => QueueMapCard();
        Map.LegendSizeChanged += QueueMapCard;
        PlayerButtons.SizeChanged += (_, _) => QueueMapCard();
        PlayerButtons.IsVisibleChanged += (_, _) => QueueMapCard();
    }

    /// <summary>Places the card once the layout has caught up. A legend change comes from a render.</summary>
    private void QueueMapCard()
    {
        if (_mapCardPending) return;
        _mapCardPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, UpdateMapCard);
    }

    private void UpdateMapCard()
    {
        _mapCardPending = false;
        bool shown = _vm.ShowMapCard;
        if (shown)
        {
            ShowMapCardText();
            ShowMapCardFacts();
        }
        double width = Map.ActualWidth, height = Map.ActualHeight;
        bool text = !_vm.MapCard.IsEmpty, facts = _vm.CardFacts.Length > 0;
        bool small = MapCardLayout.IsSmallMap(width, height), fits = false;
        var (cardWidth, bottom) = MapCardLayout.Place(width, _vm.WorldMiniMapVisible,
            PlayerButtons.IsVisible ? PlayerButtons.ActualWidth : 0);
        MapCard.MaxWidth = cardWidth;
        MapCard.Margin = new Thickness(MapCardLayout.Inset, MapCardLayout.Inset, 0, bottom);

        if (shown && text && !small)
        {
            // Lay out the full card, to see whether it fits. Nothing is drawn before the right parts show.
            ShowMapCardParts(MapCardLayout.Parts(shown, text, facts, collapsed: false, small, fits: true), cardWidth);
            MapCard.UpdateLayout();
            var size = MapCard.DesiredSize;
            fits = MapCardLayout.Fits(width, height, size.Width - MapCard.Margin.Left,
                size.Height - MapCard.Margin.Top - bottom, bottom, Map.LegendSize.Width, Map.LegendSize.Height);
        }
        ShowMapCardParts(MapCardLayout.Parts(shown, text, facts, _vm.MapCardCollapsed, small, fits), cardWidth);
    }

    /// <summary>The header, the instruction with its mouse actions strong, and the keys.</summary>
    private void ShowMapCardText()
    {
        MapCardTitle.Text = _vm.IsLandMode ? _landTools.PanelTitle : _vm.CurrentTool.Label;
        MapCardIcon.Data = _vm.IsLandMode ? _landTools.Icon : _vm.CurrentTool.Icon;
        var card = _vm.MapCard;
        if (ReferenceEquals(card, _shownMapCard)) return;
        _shownMapCard = card;
        MapCardInstruction.Inlines.Clear();
        foreach (var part in card.Instruction)
        {
            var run = new Run(part.Text);
            if (part.Strong)
            {
                run.FontWeight = FontWeights.SemiBold;
                run.SetResourceReference(TextElement.ForegroundProperty, "TextFillColorPrimaryBrush");
            }
            MapCardInstruction.Inlines.Add(run);
        }
        MapCardKeys.ItemsSource = card.Rows;
        MapCardKeys.Visibility = card.Rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// The facts line by line, the main numbers heavier and in the accent colour. A line of several facts breaks between
    /// them, not inside one (#776).
    /// </summary>
    private void ShowMapCardFacts()
    {
        var inlines = MapCardFacts.Inlines;
        inlines.Clear();
        foreach (var line in _vm.CardFactLines)
        {
            if (inlines.Count > 0) inlines.Add(new LineBreak());
            bool facts = line.Any(r => r.Text == ToolCardText.Separator);
            foreach (var part in line)
            {
                var run = new Run(facts && part.Text != ToolCardText.Separator ? part.Text.Replace(' ', '\u00A0') : part.Text);
                if (part.Strong)
                {
                    run.FontWeight = FontWeights.SemiBold;
                    run.SetResourceReference(TextElement.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
                }
                inlines.Add(run);
            }
        }
    }

    private void ShowMapCardParts(MapCardParts parts, double width)
    {
        static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
        // Without its header, on a small map, the card is only as wide as the facts.
        MapCard.Width = parts.Header ? width : double.NaN;
        MapCardHeader.Visibility = Shown(parts.Header);
        MapCardText.Visibility = MapCardFooter.Visibility = Shown(parts.Text);
        MapCardFactsSection.Visibility = Shown(parts.Facts);
        MapCardFactsSection.BorderThickness = new Thickness(0, parts.Header ? 1 : 0, 0, 0);
        MapCardChevron.Visibility = Shown(parts.Chevron);
        MapCard.Visibility = Shown(parts.Any);

        // The card's round corners: at the top only when the clip goes on far below the header.
        double radius = _vm.IsModernTheme ? 7 : 3;
        MapCardHeader.Clip = new RectangleGeometry(new Rect(0, 0, Math.Max(0, width - 2),
            parts.Text || parts.Facts ? 1000 : MapCardLayout.HeaderHeight), radius, radius);

        string action = _vm.MapCardCollapsed ? "Expand the map card" : "Collapse the map card";
        MapCardArrow.Data = _vm.MapCardCollapsed ? Icons.ChevronUp : Icons.ChevronDown;
        MapCardToggle.ToolTip = action;
        AutomationProperties.SetName(MapCardToggle, action);
    }

    private void MapCardToggle_Click(object sender, RoutedEventArgs e)
    {
        _vm.MapCardCollapsed = !_vm.MapCardCollapsed;
        // The tool keys, Enter and Esc go on to the map, not to the button.
        Map.Focus();
    }
}
