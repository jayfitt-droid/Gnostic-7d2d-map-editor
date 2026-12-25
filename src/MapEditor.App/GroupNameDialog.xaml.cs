using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using MapEditor.Core.GameData;

namespace MapEditor.App;

public partial class GroupNameDialog : Window
{
    private readonly Func<string, Task> _write;
    private readonly Func<string, string?> _nameError;
    private bool _writing;

    /// <param name="nameError">Checks the name. Without it, the rules for a group's file name apply.</param>
    public GroupNameDialog(string title, string action, string name, Func<string, Task> write, bool isModernTheme,
        Func<string, string?>? nameError = null)
    {
        DialogAppearance.SetIsModernTheme(this, isModernTheme);
        InitializeComponent();
        _write = write;
        _nameError = nameError ?? SavedPoiGroups.NameError;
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
        if (_nameError(name) is { } error)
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
