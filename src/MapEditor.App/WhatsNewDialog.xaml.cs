using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MapEditor.Core.Tips;

namespace MapEditor.App;

public partial class WhatsNewDialog : Window
{
    private readonly Func<bool> _canBackUp;
    private readonly Action _markSeen;
    private readonly Action<Window> _openReleaseNotes;

    public WhatsNewDialog(bool isModernTheme, Func<bool> canBackUp, Action markSeen, Action<Window> openReleaseNotes)
    {
        _canBackUp = canBackUp;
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

    /// <summary>The user chose the link of the backup card. The owner opens the window after this dialog has closed.</summary>
    public bool BackUpRequested { get; private set; }

    private void FirstLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= FirstLoaded;
        ContinueButton.Focus();
        // The link asked whether it can run before its card was in the dialog.
        CommandManager.InvalidateRequerySuggested();
        _markSeen();
    }

    private void BackUp_CanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = _canBackUp();

    private void BackUp_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        BackUpRequested = true;
        Close();
    }

    private void ReleaseNotes_Click(object sender, RoutedEventArgs e) => _openReleaseNotes(this);
}
