using System.Windows;
using System.Windows.Controls;
using System.Windows.Shell;

namespace MapEditor.App;

/// <summary>Caption content for a window with WindowChrome.CaptionHeight set to CaptionHeight.</summary>
public partial class DialogBanner : UserControl
{
    public const double CaptionHeight = 116;

    public static readonly DependencyProperty HeadingProperty =
        DependencyProperty.Register(nameof(Heading), typeof(string), typeof(DialogBanner));
    public static readonly DependencyProperty SubtitleProperty =
        DependencyProperty.Register(nameof(Subtitle), typeof(string), typeof(DialogBanner), new PropertyMetadata(string.Empty));
    public static readonly DependencyProperty SubtitleDetailProperty =
        DependencyProperty.Register(nameof(SubtitleDetail), typeof(object), typeof(DialogBanner));
    public static readonly DependencyProperty ArtworkProperty =
        DependencyProperty.Register(nameof(Artwork), typeof(object), typeof(DialogBanner));
    public static readonly DependencyProperty CanCloseProperty =
        DependencyProperty.Register(nameof(CanClose), typeof(bool), typeof(DialogBanner), new PropertyMetadata(true));

    public string Heading { get => (string)GetValue(HeadingProperty); set => SetValue(HeadingProperty, value); }
    public string Subtitle { get => (string)GetValue(SubtitleProperty); set => SetValue(SubtitleProperty, value); }
    public object? SubtitleDetail { get => GetValue(SubtitleDetailProperty); set => SetValue(SubtitleDetailProperty, value); }
    public object? Artwork { get => GetValue(ArtworkProperty); set => SetValue(ArtworkProperty, value); }
    public bool CanClose { get => (bool)GetValue(CanCloseProperty); set => SetValue(CanCloseProperty, value); }

    /// <summary>
    /// A lower banner without artwork, for small dialogs: as high as its text, which runs up to the close button.
    /// It sets its window's CaptionHeight to its own height.
    /// </summary>
    public bool IsCompact
    {
        get => _isCompact;
        set
        {
            _isCompact = value;
            if (!value) return;
            Height = double.NaN;
            HeadingText.FontSize = 23;
            TextPanel.Margin = new Thickness(24, 18, 48, 18);
            // The bottom margin takes the contours out of the banner's own height; the grid clips them.
            Contours.VerticalAlignment = VerticalAlignment.Top;
            Contours.Width = 240;
            Contours.Height = 116;
            Contours.Margin = new Thickness(0, 0, 0, -116);
        }
    }

    /// <summary>A banner with artwork that grows with its text, for a heading and subtitle of any length.</summary>
    public bool GrowsWithText
    {
        get => _growsWithText;
        set
        {
            _growsWithText = value;
            if (!value) return;
            Height = double.NaN;
            MinHeight = 126;
            HeadingText.TextWrapping = TextWrapping.Wrap;
            TextPanel.Margin = new Thickness(24, 18, 180, 18);
        }
    }

    private bool _isCompact;
    private bool _growsWithText;

    public DialogBanner()
    {
        InitializeComponent();
        SizeChanged += (_, _) => FitCaption();
    }

    private void FitCaption()
    {
        if (!(_isCompact || _growsWithText) || Window.GetWindow(this) is not { } window || WindowChrome.GetWindowChrome(window) is not { } shared) return;
        var chrome = (WindowChrome)shared.Clone();
        chrome.CaptionHeight = ActualHeight;
        WindowChrome.SetWindowChrome(window, chrome);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Window.GetWindow(this)?.Close();
}
