using System.Windows;
using System.Windows.Controls;
using MapEditor.Core.Tips;

namespace MapEditor.App;

public partial class WhatsNewDialog : Window
{
    private readonly Action _markSeen;
    private readonly Action<Window> _openReleaseNotes;

    public WhatsNewDialog(bool isModernTheme, Action markSeen, Action<Window> openReleaseNotes)
    {
        _markSeen = markSeen;
        _openReleaseNotes = openReleaseNotes;
        DialogAppearance.SetIsModernTheme(this, isModernTheme);
        InitializeComponent();
        foreach (var card in WhatsNew.Cards)
        {
            if (Cards.Children.Count > 0)
                Cards.Children.Add(new Border { Style = (Style)FindResource("DialogFlatDivider"), Margin = new Thickness(10, 0, 10, 0) });
            Cards.Children.Add(new WhatsNewCardView(card));
        }
        DialogMonitorFit.Attach(this);
        Loaded += FirstLoaded;
    }

    private void FirstLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= FirstLoaded;
        ContinueButton.Focus();
        _markSeen();
    }

    private void ReleaseNotes_Click(object sender, RoutedEventArgs e) => _openReleaseNotes(this);
}
