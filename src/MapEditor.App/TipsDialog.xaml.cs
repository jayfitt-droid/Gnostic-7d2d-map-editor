using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using MapEditor.Core.Tips;

namespace MapEditor.App;

public partial class TipsDialog : Window
{
    private readonly Action<bool> _saveShowAtStartup;
    private readonly Action<int> _saveNextTip;
    private int _nextTip;

    public TipsDialog(bool isModernTheme, bool showAtStartup, int nextTip, Action<bool> saveShowAtStartup, Action<int> saveNextTip)
    {
        DialogAppearance.SetIsModernTheme(this, isModernTheme);
        InitializeComponent();
        ShowAtStartup.IsChecked = showAtStartup;
        _nextTip = nextTip;
        _saveShowAtStartup = saveShowAtStartup;
        _saveNextTip = saveNextTip;
        RenderNextTip();
        Loaded += FirstTip_Loaded;
    }

    private void FirstTip_Loaded(object sender, RoutedEventArgs e)
    {
        Loaded -= FirstTip_Loaded;
        CloseButton.Focus();
        AnnounceAndSaveTip();
    }

    private void ShowAtStartup_Click(object sender, RoutedEventArgs e) => _saveShowAtStartup(ShowAtStartup.IsChecked == true);

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        RenderNextTip();
        AnnounceAndSaveTip();
    }

    private void RenderNextTip()
    {
        var (tip, nextIndex) = StartupTips.Choose(_nextTip);
        var parts = StartupTips.Parse(tip.Body).ToArray();
        TipTitle.Text = tip.Title;
        TipImage.Data = TipGeometry(tip.Icon);
        TipBody.Inlines.Clear();
        for (int i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            if (part.Kind == TipPartKind.Key)
            {
                var keys = new StackPanel { Orientation = Orientation.Horizontal };
                keys.Children.Add(KeyCap(part.Text));
                // Keep a shortcut such as Ctrl+F together on one line.
                while (i + 2 < parts.Length && parts[i + 1] is { Kind: TipPartKind.Text, Text: "+" }
                    && parts[i + 2].Kind == TipPartKind.Key)
                {
                    keys.Children.Add(new TextBlock { Text = "+", VerticalAlignment = VerticalAlignment.Center });
                    keys.Children.Add(KeyCap(parts[i + 2].Text));
                    i += 2;
                }
                TipBody.Inlines.Add(new InlineUIContainer(keys) { BaselineAlignment = BaselineAlignment.Center });
                continue;
            }

            string text = part.Text;
            if (text.EndsWith(' ') && i + 1 < parts.Length && parts[i + 1].Kind == TipPartKind.Key)
                text = text[..^1] + '\u00a0';
            var run = new Run(text);
            if (part.Kind == TipPartKind.Bold)
            {
                run.FontWeight = FontWeights.SemiBold;
                run.SetResourceReference(TextElement.ForegroundProperty, "TextFillColorPrimaryBrush");
            }
            TipBody.Inlines.Add(run);
        }
        AutomationProperties.SetName(TipBody, $"{tip.Title}. {StartupTips.PlainText(parts)}");
        _nextTip = nextIndex;
    }

    private void AnnounceAndSaveTip()
    {
        FrameworkElementAutomationPeer.CreatePeerForElement(TipBody)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        _saveNextTip(_nextTip);
    }

    private Border KeyCap(string key)
    {
        var label = new TextBlock { Text = key, FontSize = 12, TextAlignment = TextAlignment.Center };
        label.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        return new Border { Style = (Style)FindResource("TipKeyCap"), Child = label };
    }

    private static Geometry TipGeometry(TipIcon icon) => icon switch
    {
        TipIcon.Ruler => Icons.Ruler,
        TipIcon.Pan => Icons.Pan,
        TipIcon.Brush => Icons.Brush,
        TipIcon.MultiSelect => Icons.MultiSelect,
        TipIcon.Flatten => Icons.Flatten,
        TipIcon.Prefab => Icons.Prefab,
        TipIcon.Layers => Icons.Layers,
        TipIcon.MountainRange => Icons.MountainRange,
        TipIcon.Search => Icons.Search,
        TipIcon.Road => Icons.Road,
        TipIcon.Swap => Icons.Swap,
        TipIcon.Stamp => Icons.Stamp,
        TipIcon.Star => Icons.Star,
        TipIcon.Water => Icons.Water,
        TipIcon.Validate => Icons.Validate,
        TipIcon.CameraPath => Icons.CameraPath,
        TipIcon.Messages => Icons.Messages,
        TipIcon.Archive => Icons.Archive,
        _ => Icons.Info,
    };
}
