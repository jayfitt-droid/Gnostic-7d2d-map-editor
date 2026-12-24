using System.Windows;
using System.Windows.Controls;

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

    public DialogBanner() => InitializeComponent();

    private void Close_Click(object sender, RoutedEventArgs e) => Window.GetWindow(this)?.Close();
}
