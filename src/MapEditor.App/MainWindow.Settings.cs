using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using MapEditor.Core.GameData;
using MapEditor.Core.GameLink;
using MapEditor.Core.IO;
using MapEditor.Core.Localization;
using MapEditor.Core.Messages;
using MapEditor.Core.Theming;

namespace MapEditor.App;

public partial class MainWindow
{
    public static readonly RoutedUICommand SettingsCommand = new("Settings", nameof(SettingsCommand), typeof(MainWindow));

    private SettingsDialog? _settingsDialog;

    internal string? SettingsUserDataFolder => _install?.UserData.Root;

    private string? _prefabGameFolder;
    private readonly HashSet<string> _prefabPromptsOpen = new(StringComparer.OrdinalIgnoreCase);

    internal bool HasLoadedPrefabGameFolder => _prefabGameFolder is not null;

    internal PrefabSources EnabledPrefabSources =>
        PrefabSourceSettings.ForFolder(_settings.PrefabSourcesByGameFolder, _prefabGameFolder) ?? PrefabSources.All;

    internal (int Mods, int Local) PrefabSourceCounts => _vm.Prefabs.OptionalSourceCounts();

    private void UpdateGeneratorPrefabs() => _vm.GeneratorPrefabs = _vm.Prefabs.ForGenerator(EnabledPrefabSources);

    private void OfferPrefabSources(string folder, PrefabLibrary prefabs)
    {
        if (!Environment.UserInteractive || !IsVisible || Application.Current is not App app || IsSmokeTest) return;
        var counts = prefabs.OptionalSourceCounts();
        if (!PrefabSourceSettings.ShouldAsk(_settings.PrefabSourcesByGameFolder, folder, counts)
            || !_prefabPromptsOpen.Add(folder)) return;

        try
        {
            var sources = new List<string>();
            if (counts.Mods > 0) sources.Add($"{counts.Mods:N0} from Mods");
            if (counts.Local > 0) sources.Add($"{counts.Local:N0} from LocalPrefabs");
            Window owner = app.Windows.OfType<Window>().FirstOrDefault(window => window.IsActive)
                ?? (_settingsDialog is { IsVisible: true } dialog ? dialog : this);
            var answer = ThemedMessageBox.Show(owner,
                new("Use the extra prefabs?", $"This game folder has extra prefabs: {string.Join(" and ", sources)}.")
                {
                    Body = "If you don't use them, the generator doesn't place them and the prefab list doesn't show them. "
                        + "To change this later, open Edit > Settings... > Prefabs.",
                },
                "Prefab Sources", MessageBoxButton.YesNo, MessageBoxImage.Question, ["Use them", "Don't use them"],
                defaultResult: MessageBoxResult.Yes, dismissResult: MessageBoxResult.Yes);
            var enabled = PrefabSources.All;
            if (answer == MessageBoxResult.No)
            {
                if (counts.Mods > 0) enabled &= ~PrefabSources.Mods;
                if (counts.Local > 0) enabled &= ~PrefabSources.Local;
            }
            SavePrefabSources(folder, enabled);
        }
        finally
        {
            _prefabPromptsOpen.Remove(folder);
        }
    }

    private void SavePrefabSources(string folder, PrefabSources enabled)
    {
        PrefabSourceSettings.SetForFolder(_settings.PrefabSourcesByGameFolder, folder, enabled);
        if (!_settings.Save()) _vm.Report("Couldn't save the prefab source settings. Details are in crash.log.", MessageKind.Warning);
        UpdateGeneratorPrefabs();
        _groupRowsLoad = InstallGroupRows(_install, _vm.GeneratorPrefabs);
    }

    internal async Task SetPrefabSourcesAsync(PrefabSources enabled)
    {
        if (_prefabGameFolder is not { } folder) return;
        SavePrefabSources(folder, enabled);
        await ReplanTownsAsync();
    }

    internal string WorldBackupFolder => _settings.WorldBackupFolder ?? WorldBackup.DefaultFolder();

    /// <summary>Asks for the world backup folder and saves it. Used by Settings and by Back Up World.</summary>
    internal void ChooseWorldBackupFolder(Window owner)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Select the world backup folder" };
        if (Directory.Exists(WorldBackupFolder)) dialog.InitialDirectory = WorldBackupFolder;
        if (dialog.ShowDialog(owner) != true) return;
        if (WorldBackup.FolderError(dialog.FolderName, UserData.GeneratedWorldsDir, UserData.SavesDir) is { } error)
        {
            ThemedMessageBox.Show(owner, new("Can't use this backup folder", "The backup folder wasn't changed.") { Box = error }, "World Backup Folder", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        _settings.WorldBackupFolder = WorldFiles.SameFolder(dialog.FolderName, WorldBackup.DefaultFolder())
            ? null : WorldFiles.NormalizeFolder(dialog.FolderName);
        if (!_settings.Save()) _vm.Report("Couldn't save the world backup folder. Details are in crash.log.", MessageKind.Warning);
    }

    private bool CanOpenSettings => _vm.IsWorldMode && _settingsDialog is null;

    private void Settings_CanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = CanOpenSettings;

    private async void Settings_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        // A modal window disables its owner, so only the active editor may open Settings.
        if (!CanOpenSettings || !IsActive) return;
        var dialog = new SettingsDialog(this, _vm.IsModernTheme, _chosenTheme, ColourModeSetting.Parse(_settings.ColourMode), _settings.Language,
            _vm.Autosave, _settings.CheckForUpdatesAtStart, _settings.ShowTipsAtStart, _settings.TeleportAfterExport, _settings.ShowPlayerOnConnect,
            _settings.EditorToFrontOnShow, _settings.SaveBackupsToKeep, _settings.ProtectPlayerInFlight);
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

        return theme == AppSettings.ModernTheme != _vm.IsModernTheme && OfferSettingsRestart(owner,
            new("Restart the editor now?", "The ", theme, " theme starts when the editor restarts."), "Theme",
            ["Restart now", "Later"], $"The {theme} theme starts the next time you open the editor.");
    }

    internal bool ChooseLanguage(Window owner, string setting)
    {
        if (setting == _settings.Language) return false;
        _settings.Language = setting;
        _settings.Save();

        var language = LanguageOptions.Resolve(setting, CultureInfo.CurrentUICulture, LanguageOptions.Available);
        var text = LocalizedText.Shared;
        return !language.Culture.Equals(text.Culture) && OfferSettingsRestart(owner,
            new(text.Get("Common_RestartQuestion"), text.Format("Settings_LanguageStartsAfterRestart", language.Name)),
            text.Get("Settings_Language"), [text.Get("Common_RestartNow"), text.Get("Common_Later")],
            text.Format("Settings_LanguageStartsNextTime", language.Name));
    }

    private bool OfferSettingsRestart(Window owner, MessageBoxContent message, string title, string[] buttons, string waitStatus)
    {
        // The restart and any save prompt run after the Settings dialog closes.
        if (ThemedMessageBox.Show(owner, message, title, MessageBoxButton.YesNo, MessageBoxImage.Question, buttons) != MessageBoxResult.Yes)
            return false;
        if (!_documentController.Activity.MustWaitToClose) return true;
        _vm.Status = waitStatus;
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

    internal void SetTeleportAfterExport(bool enabled)
    {
        _settings.TeleportAfterExport = enabled;
        SaveGameLinkSetting();
    }

    internal void SetShowPlayerOnConnect(bool enabled)
    {
        _settings.ShowPlayerOnConnect = enabled;
        SaveGameLinkSetting();
    }

    internal void SetEditorToFrontOnShow(bool enabled)
    {
        _settings.EditorToFrontOnShow = enabled;
        SaveGameLinkSetting();
    }

    internal void SetSaveBackupsToKeep(int keep)
    {
        _settings.SaveBackupsToKeep = keep;
        SaveGameLinkSetting();
    }

    internal void SetProtectPlayerInFlight(bool enabled)
    {
        _settings.ProtectPlayerInFlight = enabled;
        SaveGameLinkSetting();
    }

    /// <summary>The Settings window's note that the running or installed Game Link is too old (#777), or null.</summary>
    internal string? GameLinkSettingsNote =>
        GameLinkInstallation.Find(_install).NeedsSettingsUpdate(_cameraPathGameStatus?.ModVersion)
            ? $"The settings for save backups and player protection need {GameLinkInstallation.PackageName(_install?.MajorVersion ?? 3)}. " +
                "Until then, a rebuild keeps 3 backups and camera flights do not protect the player."
            : null;

    internal string? GameLinkNotInstalledNote =>
        GameLinkInstallation.NotInstalledNote(GameLinkInstallation.Find(_install), _install);

    private void SaveGameLinkSetting()
    {
        if (!_settings.Save()) _vm.Report("Couldn't save the Game Link setting. Details are in crash.log.", MessageKind.Warning);
    }
}
