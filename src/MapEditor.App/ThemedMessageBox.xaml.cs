using System.Media;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Shapes;
using MapEditor.Core.Messages;

namespace MapEditor.App;

/// <summary>
/// A message box in the design of the editor's dialogs, in place of the Windows one. It answers as
/// <see cref="MessageBox.Show(Window, string, string, MessageBoxButton, MessageBoxImage)"/> does: Enter picks the
/// default (OK or Yes, unless the caller names another button), Esc or the close button cancels (Cancel, else No,
/// else OK), and Ctrl+C copies the message.
/// </summary>
public partial class ThemedMessageBox : Window
{
    private readonly MessageBoxContent _content;
    private MessageBoxResult _result;

    private ThemedMessageBox(MessageBoxContent content, string caption, MessageBoxButton buttons, MessageBoxImage image,
        IReadOnlyList<string>? labels, MessageBoxResult defaultResult, MessageBoxResult dismissResult, MessageArtwork artwork)
    {
        // Not from the owner: the box can open before the main window is ready.
        DialogAppearance.SetIsModernTheme(this, ModernTheme.IsOn);
        InitializeComponent();
        DialogMonitorFit.Attach(this);
        _content = content;
        Title = caption;
        ShowContent(content, image);
        Banner.Artwork = MessageHeaderArtwork.Build(artwork, image);

        var choices = buttons switch
        {
            MessageBoxButton.OKCancel => new[] { MessageBoxResult.OK, MessageBoxResult.Cancel },
            MessageBoxButton.YesNo => [MessageBoxResult.Yes, MessageBoxResult.No],
            MessageBoxButton.YesNoCancel => [MessageBoxResult.Yes, MessageBoxResult.No, MessageBoxResult.Cancel],
            _ => [MessageBoxResult.OK],
        };
        var cancelResult = choices.Contains(dismissResult) ? dismissResult
            : choices.Contains(MessageBoxResult.Cancel) ? MessageBoxResult.Cancel
            : choices.Contains(MessageBoxResult.No) ? MessageBoxResult.No
            : MessageBoxResult.OK;
        _result = cancelResult;
        int defaultIndex = Math.Max(0, Array.IndexOf(choices, defaultResult));
        for (int i = 0; i < choices.Length; i++)
        {
            var choice = choices[i];
            string label = labels is not null && i < labels.Count ? labels[i] : choice.ToString();
            var button = new Button
            {
                // A TextBlock has no access keys: WPF fires one without Alt when a button has the focus (#389).
                Content = new TextBlock { Text = label },
                MinWidth = 102,
                Height = 36,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(10, 4, 0, 4),
                IsDefault = i == defaultIndex,
                IsCancel = choice == cancelResult && choices.Length > 1,
            };
            AutomationProperties.SetName(button, label);
            button.SetResourceReference(StyleProperty, i == defaultIndex ? "DialogAccentButton" : "DialogButton");
            button.Click += (_, _) =>
            {
                _result = choice;
                Close();
            };
            Buttons.Children.Add(button);
        }
        Loaded += (_, _) =>
        {
            ((Button)Buttons.Children[defaultIndex]).Focus();
            (image switch
            {
                MessageBoxImage.Error => SystemSounds.Hand,
                MessageBoxImage.Warning => SystemSounds.Exclamation,
                MessageBoxImage.Question => SystemSounds.Question,
                MessageBoxImage.Information => SystemSounds.Asterisk,
                _ => null,
            })?.Play();
        };
    }

    private void ShowContent(MessageBoxContent content, MessageBoxImage image)
    {
        Banner.Heading = content.Heading;
        if (content.Line.Length > 0)
        {
            var name = new Run(content.Name) { FontWeight = FontWeights.SemiBold };
            name.SetResourceReference(TextElement.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
            var line = new TextBlock { FontSize = 15, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
            line.SetResourceReference(StyleProperty, "DialogSecondaryText");
            line.Inlines.AddRange(new[] { new Run(content.LineStart), name, new Run(content.LineEnd) });
            Banner.SubtitleDetail = line;
        }

        bool hasBox = content.BoxTitle.Length + content.Box.Length > 0;
        if (hasBox)
        {
            bool isError = image == MessageBoxImage.Error;
            if (isError) ColouredBox.Style = (Style)Resources["ErrorBox"];
            string colour = isError ? "SystemFillColorCriticalBrush" : "SystemFillColorCautionBrush";
            BoxIcon.Data = isError ? Icons.IssueError : Icons.ActivityIssues;
            BoxIcon.SetResourceReference(Shape.StrokeProperty, colour);
            BoxTitle.SetResourceReference(TextBlock.ForegroundProperty, colour);
            SetText(BoxTitle, content.BoxTitle);
            SetText(BoxDetail, content.Box);
            if (content.BoxTitle.Length > 0) BoxDetail.Margin = new Thickness(0, 4, 0, 0);
        }
        else
            ColouredBox.Visibility = Visibility.Collapsed;

        SetText(BodyText, content.Body);
        if (hasBox) BodyText.Margin = new Thickness(0, 14, 0, 0);
        else if (content.Body.Length == 0)
        {
            // Only the banner and the buttons: the banner's own line parts them.
            BodyScroll.Visibility = Visibility.Collapsed;
            Footer.BorderThickness = default;
        }

        static void SetText(TextBlock block, string text)
        {
            block.Text = text;
            if (text.Length == 0) block.Visibility = Visibility.Collapsed;
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        DialogAppearance.CopyOnCtrlC(e, $"{Title}\n\n{_content.ToText()}");
        // The focus stays on the buttons, so a long text scrolls from there.
        if (e.Key is not (Key.PageUp or Key.PageDown)) return;
        if (e.Key == Key.PageUp) BodyScroll.PageUp();
        else BodyScroll.PageDown();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        // A lone OK closes on Esc too, as in Windows.
        if (e.Key != Key.Escape || Buttons.Children.Count != 1) return;
        Close();
        e.Handled = true;
    }

    /// <param name="labels">Words for the buttons in order (for example Save, Don't save, Cancel); the answers stay the same.</param>
    /// <param name="defaultResult">The button that Enter picks and that has the focus, for example Cancel before a risky
    /// change; the first button if this is None or not one of the buttons.</param>
    /// <param name="dismissResult">The answer for Esc or the close button, if supplied and present in the choices.</param>
    public static MessageBoxResult Show(Window? owner, MessageBoxContent content, string caption,
        MessageBoxButton buttons, MessageBoxImage image, IReadOnlyList<string>? labels = null,
        MessageBoxResult defaultResult = MessageBoxResult.None, MessageBoxResult dismissResult = MessageBoxResult.None,
        MessageArtwork artwork = MessageArtwork.OfKind)
    {
        var box = new ThemedMessageBox(content, caption, buttons, image, labels, defaultResult, dismissResult, artwork);
        if (owner is { IsLoaded: true })
            box.Owner = owner;
        else
            box.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        box.ShowDialog();
        return box._result;
    }
}
