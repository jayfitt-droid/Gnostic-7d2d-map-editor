using System.Windows;
using System.Windows.Documents;
using System.Windows.Threading;
using MapEditor.Core.Layout;
using MapEditor.Core.Ops;

namespace MapEditor.App;

public partial class MainWindow
{
    private bool _mapCardPending;

    /// <summary>Keeps the map card (#773) in step with the map's size, its overlays and the card's text.</summary>
    private void InitializeMapCard()
    {
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.CardInstruction) or nameof(MainViewModel.CardFacts) or nameof(MainViewModel.WorldMiniMapVisible))
                QueueMapCard();
            if (e.PropertyName == nameof(MainViewModel.SelectedTool)) ToolPanelScroll.ScrollToTop();
        };
        Map.SizeChanged += (_, _) => QueueMapCard();
        Map.LegendSizeChanged += QueueMapCard;
        PlayerButtons.SizeChanged += (_, _) => QueueMapCard();
        PlayerButtons.IsVisibleChanged += (_, _) => QueueMapCard();
    }

    /// <summary>Places the card once the text bindings and the layout have caught up. A legend change comes from a render.</summary>
    private void QueueMapCard()
    {
        if (_mapCardPending) return;
        _mapCardPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, UpdateMapCard);
    }

    private void UpdateMapCard()
    {
        _mapCardPending = false;
        ShowMapCardFacts();
        double width = Map.ActualWidth, height = Map.ActualHeight;
        bool facts = _vm.CardFacts.Length > 0;
        var (cardWidth, bottom) = MapCardLayout.Place(width, _vm.WorldMiniMapVisible,
            PlayerButtons.IsVisible ? PlayerButtons.ActualWidth : 0);
        MapCard.MaxWidth = cardWidth;
        MapCard.Margin = new Thickness(MapCardLayout.Inset, MapCardLayout.Inset, 0, bottom);

        bool instruction = _vm.CardInstruction.Length > 0;
        if (instruction)
        {
            // Measure the card with both parts, to see whether the instruction fits.
            ShowMapCardParts(true, facts);
            MapCard.InvalidateMeasure();
            MapCardText.InvalidateMeasure();
            MapCard.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var size = MapCard.DesiredSize;
            instruction = MapCardLayout.FitsInstruction(width, height, size.Width - MapCard.Margin.Left,
                size.Height - MapCard.Margin.Top - bottom, bottom, Map.LegendSize.Width, Map.LegendSize.Height);
            MapCard.InvalidateMeasure();
        }
        ShowMapCardParts(instruction, facts);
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

    private void ShowMapCardParts(bool instruction, bool facts)
    {
        static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
        MapCardInstruction.Visibility = Shown(instruction);
        MapCardLine.Visibility = Shown(instruction && facts);
        MapCardFacts.Visibility = Shown(facts);
        MapCard.Visibility = Shown(instruction || facts);
    }
}
