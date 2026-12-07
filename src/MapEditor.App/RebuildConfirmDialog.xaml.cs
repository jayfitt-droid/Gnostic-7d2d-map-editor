using System.Media;
using System.Windows;
using System.Windows.Input;
using MapEditor.Core.GameLink;

namespace MapEditor.App;

/// <summary>
/// Asks before "Rebuild the changed chunks in the open save" (#389): a short warning, with the details folded away as
/// in Export World. Enter picks the default (Cancel when the warning says so, else Rebuild), Esc or the close button
/// cancels, and Ctrl+C copies the whole warning. Rebuild has no access key: WPF fires one without Alt when a button has
/// the focus, so one stray key would start a rebuild that Cancel guards.
/// </summary>
public partial class RebuildConfirmDialog : Window
{
    private readonly GameLinkRebuild.RebuildWarning _warning;

    private RebuildConfirmDialog(GameLinkRebuild.RebuildWarning warning)
    {
        InitializeComponent();
        _warning = warning;
        DataContext = warning;
        if (warning.Cautions.Count == 0) CautionBanner.Visibility = Visibility.Collapsed;

        var defaultButton = warning.CancelIsDefault ? CancelButton : RebuildButton;
        defaultButton.IsDefault = true;
        defaultButton.SetResourceReference(StyleProperty, "AccentButtonStyle");
        Loaded += (_, _) =>
        {
            defaultButton.Focus();
            SystemSounds.Exclamation.Play();
        };
    }

    private void Rebuild_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key != Key.C || Keyboard.Modifiers != ModifierKeys.Control) return;

        try
        {
            Clipboard.SetText($"{Title}\n\n{_warning.ToText()}");
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            // The clipboard is busy.
        }
        e.Handled = true;
    }

    public static bool Show(Window? owner, GameLinkRebuild.RebuildWarning warning)
    {
        var dialog = new RebuildConfirmDialog(warning);
        if (owner is { IsLoaded: true })
            dialog.Owner = owner;
        else
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;

        return dialog.ShowDialog() == true;
    }
}
