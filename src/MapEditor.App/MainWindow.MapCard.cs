using System.Windows;
using System.Windows.Threading;
using MapEditor.Core.Layout;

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

    private void ShowMapCardParts(bool instruction, bool facts)
    {
        static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
        MapCardInstruction.Visibility = Shown(instruction);
        MapCardLine.Visibility = Shown(instruction && facts);
        MapCardFacts.Visibility = Shown(facts);
        MapCard.Visibility = Shown(instruction || facts);
    }
}
