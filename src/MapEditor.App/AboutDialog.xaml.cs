using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace MapEditor.App;

public partial class AboutDialog : Window
{
    public AboutDialog(bool isModernTheme)
    {
        DialogAppearance.SetIsModernTheme(this, isModernTheme);
        InitializeComponent();
        // An Image picks a small frame of the .ico by itself, which is blurred on a scaled screen.
        AppIcon.Source = BitmapDecoder.Create(new Uri("pack://application:,,,/app.ico"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad)
            .Frames.MaxBy(frame => frame.PixelWidth);
        Loaded += (_, _) => OkButton.Focus();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        DialogAppearance.CopyOnCtrlC(e, $"{App.ProductName} {Updates.Version}");
    }
}
