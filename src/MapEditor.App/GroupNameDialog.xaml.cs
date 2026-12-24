using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using MapEditor.Core.GameData;

namespace MapEditor.App;

public partial class GroupNameDialog : Window
{
    private readonly Func<string, Task> _write;
    private bool _writing;

    public GroupNameDialog(string title, string action, string name, Func<string, Task> write, bool isModernTheme)
    {
        DialogAppearance.SetIsModernTheme(this, isModernTheme);
        InitializeComponent();
        _write = write;
        Title = title;
        SaveButton.Content = action;
        AutomationProperties.SetName(SaveButton, action);
        NameBox.Text = name;
        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }

    public string GroupName => NameBox.Text;

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_writing) e.Cancel = true;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_writing) return;
        string name = GroupName;
        if (SavedPoiGroups.NameError(name) is { } error)
        {
            ShowError(error);
            return;
        }
        _writing = true;
        NameBox.IsEnabled = SaveButton.IsEnabled = CancelButton.IsEnabled = Banner.CanClose = false;
        ValidationText.Visibility = Visibility.Collapsed;
        try { await _write(name); }
        catch (Exception ex) when (MainWindow.IsGroupFileError(ex))
        {
            ShowError(ex.Message);
            return;
        }
        finally
        {
            _writing = false;
            NameBox.IsEnabled = SaveButton.IsEnabled = CancelButton.IsEnabled = Banner.CanClose = true;
            NameBox.Focus();
        }
        DialogResult = true;
    }

    private void ShowError(string error)
    {
        ValidationText.Text = error;
        ValidationText.Visibility = Visibility.Visible;
        NameBox.Focus();
    }
}
