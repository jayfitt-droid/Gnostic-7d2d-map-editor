using System.Windows;
using System.Windows.Input;
using MapEditor.Core.Messages;
using MapEditor.Core.Theming;

namespace MapEditor.App;

public partial class MainWindow
{
    public static readonly RoutedUICommand SettingsCommand = new("Settings", nameof(SettingsCommand), typeof(MainWindow));

    private SettingsDialog? _settingsDialog;

    internal string? SettingsUserDataFolder => _install?.UserData.Root;

    private bool CanOpenSettings => _vm.IsWorldMode && _settingsDialog is null;

    private void Settings_CanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = CanOpenSettings;

    private async void Settings_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        // A modal window disables its owner, so only the active editor may open Settings.
        if (!CanOpenSettings || !IsActive) return;
        var dialog = new SettingsDialog(this, _chosenTheme, ColourModeSetting.Parse(_settings.ColourMode),
            _vm.Autosave, _settings.CheckForUpdatesAtStart);
        _settingsDialog = dialog;
        bool restart;
        try
        {
            restart = dialog.ShowDialog() == true;
        }
        finally
        {
            _settingsDialog = null;
        }

        if (!restart || !IsLoaded || !await _documentController.ConfirmDiscardAsync()) return;
        _documentController.CloseConfirmed = true;
        _restartWhenClosed = true;
        Close();
    }

    internal bool ChooseTheme(Window owner, string theme)
    {
        if (theme == _chosenTheme) return false;
        _chosenTheme = theme;
        _settings.Theme = theme;
        _settings.Save();

        // The restart and any save prompt run after the Settings dialog closes.
        if (theme == AppSettings.ModernTheme == _vm.IsModernTheme) return false;
        if (ThemedMessageBox.Show(owner, $"The {theme} theme starts when the editor restarts. Restart now?", "Theme",
                MessageBoxButton.YesNo, MessageBoxImage.Question, ["Restart now", "Later"]) != MessageBoxResult.Yes)
            return false;
        if (!_documentController.Activity.MustWaitToClose) return true;
        _vm.Status = $"The {theme} theme starts the next time you open the editor.";
        return false;
    }

    internal void SetAutosave(bool enabled)
    {
        _vm.Autosave = enabled;
        _settings.Autosave = enabled;
        if (_settings.Save()) _initialViewSettings.Autosave = enabled;
        else _vm.Report("Couldn't save the autosave setting. Details are in crash.log.", MessageKind.Warning);
    }

    internal void SetCheckForUpdatesAtStart(bool enabled)
    {
        _settings.CheckForUpdatesAtStart = enabled;
        if (!_settings.Save()) _vm.Report("Couldn't save the update setting. Details are in crash.log.", MessageKind.Warning);
    }
}
