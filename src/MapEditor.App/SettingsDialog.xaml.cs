using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using MapEditor.Core.GameData;
using MapEditor.Core.GameLink;
using MapEditor.Core.IO;
using MapEditor.Core.Localization;
using MapEditor.Core.Settings;
using MapEditor.Core.Theming;

namespace MapEditor.App;

public partial class SettingsDialog : Window
{
    private readonly MainWindow _main;
    private bool _refreshingGameFolders;
    private bool _changingGameFolders;
    private bool _choosingGameFolder;
    private bool _changingPrefabSources;
    private bool _choosingLanguage;
    private string _selectedLanguage = LanguageOptions.System;

    private sealed record LanguageChoice(string Setting, string Label)
    {
        public override string ToString() => Label;
    }

    private ListBoxItem _lastSection;
    private IReadOnlyList<SettingMatch> _matches = [];

    public bool IsModernTheme { get; }

    internal SettingsDialog(MainWindow main, bool isModernTheme, string theme, ColourMode colours, string language,
        bool autosave, bool checkForUpdates, bool showTipsAtStart, bool teleportAfterExport, bool showPlayerOnConnect, bool editorToFrontOnShow,
        int saveBackupsToKeep, bool protectPlayerInFlight)
    {
        _main = main;
        IsModernTheme = isModernTheme;
        InitializeComponent();
        _lastSection = GeneralSection;
        SearchBox.TextChanged += SearchBox_TextChanged;
        Sections.SelectionChanged += Sections_SelectionChanged;
        // Game Link may be installed while the dialog is open (#784).
        Activated += (_, _) => { if (Sections.SelectedItem == GameLinkSection) RefreshGameLinkNote(); };
        Owner = main;
        InitializeLanguages(language);
        ThemeFlat.IsChecked = theme == AppSettings.FlatTheme;
        ThemeModern.IsChecked = theme == AppSettings.ModernTheme;
        ColourSystem.IsChecked = colours == ColourMode.System;
        ColourLight.IsChecked = colours == ColourMode.Light;
        ColourDark.IsChecked = colours == ColourMode.Dark;
        Autosave.IsChecked = autosave;
        CheckForUpdates.IsChecked = checkForUpdates;
        ShowTipsAtStart.IsChecked = showTipsAtStart;
        TeleportAfterExport.IsChecked = teleportAfterExport;
        ShowPlayerOnConnect.IsChecked = showPlayerOnConnect;
        EditorToFrontOnShow.IsChecked = editorToFrontOnShow;
        SaveBackupsToKeep.ItemsSource = GameLinkClient.BackupChoices;
        SaveBackupsToKeep.SelectedItem = GameLinkClient.BackupsToKeep(saveBackupsToKeep);
        // Hooked after the value is set, so that opening the window saves nothing.
        SaveBackupsToKeep.SelectionChanged += SaveBackupsToKeep_SelectionChanged;
        ProtectPlayerInFlight.IsChecked = protectPlayerInFlight;
        RefreshGameFolders();
    }

    private void Sections_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Sections.SelectedItem is not ListBoxItem section) return;
        _lastSection = section;
        SearchBox.Clear();
        SettingsScroll.ScrollToTop();
        if (section == GameLinkSection) RefreshGameLinkNote();
    }

    private void RefreshGameLinkNote()
    {
        string? downloadNote = _main.GameLinkNotInstalledNote;
        GameLinkDownloadNote.Text = downloadNote ?? "";
        GameLinkDownloadCard.Visibility = downloadNote is null ? Visibility.Collapsed : Visibility.Visible;
        GameLinkNoteText.Text = downloadNote is null ? _main.GameLinkSettingsNote ?? "" : "";
        GameLinkNote.Visibility = GameLinkNoteText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void GetGameLink_Click(object sender, RoutedEventArgs e) => _main.OpenGameLinkDownloadPage(this);

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        string query = SearchBox.Text;
        bool searching = !string.IsNullOrWhiteSpace(query);
        ClearSearch.Visibility = query.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        SearchPlaceholder.Visibility = query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        SearchPanel.Visibility = searching ? Visibility.Visible : Visibility.Collapsed;
        Sections.SelectedItem = searching ? null : _lastSection;

        _matches = SettingsSearch.Find(query);
        SearchResults.AlternationCount = _matches.Count;
        SearchResults.ItemsSource = _matches;
        ResultCount.Text = LocalizedText.Shared.Plural("Settings_Results", _matches.Count);
        NoResults.Text = _matches.Count == 0 && searching ? $"No settings match \"{query.Trim()}\"." : "";
        NoResults.Visibility = NoResults.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        SettingsScroll.ScrollToTop();
    }

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        SearchBox.Clear();
        SearchBox.Focus();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && !GameFolders.IsDropDownOpen && !LanguageBox.IsDropDownOpen)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
        else if (SearchBox.IsKeyboardFocusWithin && e.Key == Key.Enter)
        {
            e.Handled = true;
            if (_matches.Count > 0) OpenSearchResult(_matches[0]);
        }
        else if (SearchBox.IsKeyboardFocusWithin && e.Key == Key.Escape && SearchBox.Text.Length > 0)
        {
            e.Handled = true;
            SearchBox.Clear();
        }
    }

    private void SearchResult_Click(object sender, RoutedEventArgs e) =>
        OpenSearchResult((SettingMatch)((Button)sender).DataContext);

    private void SearchResult_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        OpenSearchResult((SettingMatch)((Button)sender).DataContext);
    }

    private void OpenSearchResult(SettingMatch match)
    {
        _lastSection = match.Section switch
        {
            SettingsSection.General => GeneralSection,
            SettingsSection.Game => GameSection,
            SettingsSection.GameLink => GameLinkSection,
            SettingsSection.Prefabs => PrefabsSection,
            SettingsSection.Appearance => AppearanceSection,
            _ => throw new ArgumentOutOfRangeException(nameof(match))
        };
        string query = SearchBox.Text;
        SearchBox.Clear();

        Control target = match.Id switch
        {
            SettingId.Autosave => Autosave,
            SettingId.CheckForUpdates => CheckForUpdates,
            SettingId.ShowTipsAtStart => ShowTipsAtStart,
            SettingId.TeleportAfterExport => TeleportAfterExport,
            SettingId.ShowPlayerOnConnect => ShowPlayerOnConnect,
            SettingId.EditorToFrontOnShow => EditorToFrontOnShow,
            SettingId.SaveBackupsToKeep => SaveBackupsToKeep,
            SettingId.ProtectPlayerInFlight => ProtectPlayerInFlight,
            SettingId.GameFolder => GameFolders.IsEnabled ? GameFolders : BrowseGameFolder,
            SettingId.UserDataFolder => ChangeUserDataFolder,
            SettingId.WorldBackupFolder => ChangeWorldBackupFolder,
            SettingId.ModPrefabs => UseModPrefabs,
            SettingId.LocalPrefabs => UseLocalPrefabs,
            SettingId.Language => LanguageBox,
            SettingId.Theme => SettingsSearch.ThemeTarget(query, ThemeModern.IsChecked == true ? AppSettings.ModernTheme : AppSettings.FlatTheme)
                == AppSettings.ModernTheme ? ThemeModern : ThemeFlat,
            SettingId.Colours => SettingsSearch.ColourTarget(query, ColourDark.IsChecked == true ? ColourMode.Dark :
                ColourLight.IsChecked == true ? ColourMode.Light : ColourMode.System) switch
            {
                ColourMode.Dark => ColourDark,
                ColourMode.Light => ColourLight,
                _ => ColourSystem,
            },
            _ => throw new ArgumentOutOfRangeException(nameof(match))
        };
        UpdateLayout();
        target.BringIntoView();
        if (!target.Focus()) _lastSection.Focus();
    }

    internal void RefreshGameFolders()
    {
        _refreshingGameFolders = true;
        try
        {
            var folders = _main.GetRecentGameFolders();
            var current = folders.FirstOrDefault(folder => folder.IsCurrent);
            GameFolders.ItemsSource = folders;
            GameFolders.SelectedItem = current;
            NoGameFolderText.Visibility = current is null ? Visibility.Visible : Visibility.Collapsed;
            string? userData = _main.SettingsUserDataFolder;
            UserDataFolderText.Text = userData ?? "No game folder selected";
            bool canChangeFolders = !_changingGameFolders && !_changingPrefabSources;
            GameFolders.IsEnabled = canChangeFolders && folders.Count > 0;
            BrowseGameFolder.IsEnabled = canChangeFolders;
            ChangeUserDataFolder.IsEnabled = canChangeFolders && userData is not null;
            WorldBackupFolderText.Text = _main.WorldBackupFolder;
            RefreshPrefabSources();
            RefreshGameLinkNote();
        }
        finally
        {
            _refreshingGameFolders = false;
        }
    }

    /// <summary>
    /// A closed ComboBox changes its selection on arrow keys and the mouse wheel. A game folder change reloads all
    /// game data, so only a choice made in the open list counts: other changes go back to the current folder.
    /// </summary>
    private void GameFolders_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshingGameFolders || _changingGameFolders || _choosingGameFolder) return;
        RefreshGameFolders();
    }

    // Enter changes the selection after IsDropDownOpen becomes false and before DropDownClosed.
    private void GameFolders_DropDownOpened(object sender, EventArgs e) => _choosingGameFolder = true;

    private void GameFolders_DropDownClosed(object sender, EventArgs e)
    {
        // Read the committed selection before the next input can change it.
        Dispatcher.BeginInvoke(DispatcherPriority.Normal, async () =>
        {
            _choosingGameFolder = false;
            if (!IsVisible || _refreshingGameFolders || _changingGameFolders || _changingPrefabSources ||
                GameFolders.SelectedItem is not RecentGameFolder { IsCurrent: false } folder) return;
            await ChangeFoldersAsync(() => _main.SelectRecentGameFolderAsync(this, folder.Path));
        });
    }

    /// <summary>Up and Down open the list, so the keyboard picks a folder there and Enter chooses it.</summary>
    private void GameFolders_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (GameFolders.IsDropDownOpen || e.Key is not (Key.Up or Key.Down)) return;
        GameFolders.IsDropDownOpen = true;
        e.Handled = true;
    }

    private async void BrowseGameFolder_Click(object sender, RoutedEventArgs e) =>
        await ChangeFoldersAsync(() => _main.BrowseGameFolderAsync(this));

    private async void ChangeUserDataFolder_Click(object sender, RoutedEventArgs e) =>
        await ChangeFoldersAsync(() => _main.ChangeUserDataFolderAsync(this));

    private void ChangeWorldBackupFolder_Click(object sender, RoutedEventArgs e)
    {
        _main.ChooseWorldBackupFolder(this);
        WorldBackupFolderText.Text = _main.WorldBackupFolder;
    }

    private async Task ChangeFoldersAsync(Func<Task> change)
    {
        if (_changingGameFolders || _changingPrefabSources) return;
        _changingGameFolders = true;
        GameFolders.IsEnabled = BrowseGameFolder.IsEnabled = ChangeUserDataFolder.IsEnabled = false;
        UseModPrefabs.IsEnabled = UseLocalPrefabs.IsEnabled = false;
        try
        {
            await change();
        }
        finally
        {
            _changingGameFolders = false;
            if (IsVisible) RefreshGameFolders();
        }
    }

    private void RefreshPrefabSources()
    {
        var enabled = _main.EnabledPrefabSources;
        UseModPrefabs.IsChecked = enabled.HasFlag(PrefabSources.Mods);
        UseLocalPrefabs.IsChecked = enabled.HasFlag(PrefabSources.Local);
        UseModPrefabs.IsEnabled = UseLocalPrefabs.IsEnabled =
            _main.HasLoadedPrefabGameFolder && !_changingGameFolders && !_changingPrefabSources;
        var (mods, local) = _main.PrefabSourceCounts;
        AutomationProperties.SetHelpText(UseModPrefabs, PrefabCountText(mods));
        AutomationProperties.SetHelpText(UseLocalPrefabs, PrefabCountText(local));
    }

    private string PrefabCountText(int count) => !_main.HasLoadedPrefabGameFolder
        ? "No game folder loaded"
        : count == 1 ? "1 additional prefab" : $"{count:N0} additional prefabs";

    private async void PrefabSources_Click(object sender, RoutedEventArgs e)
    {
        if (_changingGameFolders || _changingPrefabSources) return;
        var enabled = PrefabSources.Game;
        if (UseModPrefabs.IsChecked == true) enabled |= PrefabSources.Mods;
        if (UseLocalPrefabs.IsChecked == true) enabled |= PrefabSources.Local;
        _changingPrefabSources = true;
        UseModPrefabs.IsEnabled = UseLocalPrefabs.IsEnabled = false;
        GameFolders.IsEnabled = BrowseGameFolder.IsEnabled = ChangeUserDataFolder.IsEnabled = false;
        try
        {
            await _main.SetPrefabSourcesAsync(enabled);
        }
        finally
        {
            _changingPrefabSources = false;
            if (IsVisible) RefreshGameFolders();
        }
    }

    private void InitializeLanguages(string saved)
    {
        var available = LanguageOptions.Available;
        var windows = LanguageOptions.Resolve(LanguageOptions.System, CultureInfo.CurrentUICulture, available);
        LanguageBox.ItemsSource = new[]
        {
            new LanguageChoice(LanguageOptions.System, LocalizedText.Shared.Format("Settings_LanguageWindows", windows.Name)),
        }.Concat(available.Select(language => new LanguageChoice(language.Culture.Name, language.Name))).ToArray();
        _selectedLanguage = LanguageOptions.Find(saved, available)?.Culture.Name ?? LanguageOptions.System;
        LanguageBox.SelectedValue = _selectedLanguage;
    }

    private void Language_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Typing and the wheel change a closed list. That does not count as a choice.
        if (!_choosingLanguage && LanguageBox.SelectedValue is string setting && setting != _selectedLanguage)
            LanguageBox.SelectedValue = _selectedLanguage;
    }

    // Enter changes the selection when the list is no longer open but before DropDownClosed, so IsDropDownOpen can't tell.
    private void Language_DropDownOpened(object sender, EventArgs e) => _choosingLanguage = true;

    private void Language_DropDownClosed(object sender, EventArgs e)
    {
        // Before the next key press or click: that can close the window, and the choice would be lost.
        Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
        {
            _choosingLanguage = false;
            if (!IsVisible || LanguageBox.SelectedValue is not string setting || setting == _selectedLanguage) return;
            _selectedLanguage = setting;
            if (_main.ChooseLanguage(this, setting)) DialogResult = true;
        });
    }

    private void Language_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (LanguageBox.IsDropDownOpen || e.Key is not (Key.Up or Key.Down)) return;
        LanguageBox.IsDropDownOpen = true;
        e.Handled = true;
    }

    private void Theme_Click(object sender, RoutedEventArgs e)
    {
        if (_main.ChooseTheme(this, (string)((RadioButton)sender).Tag)) DialogResult = true;
    }

    private void ColourMode_Click(object sender, RoutedEventArgs e) =>
        _main.SetColourMode(ColourModeSetting.Parse((string)((RadioButton)sender).Tag));

    private void Autosave_Click(object sender, RoutedEventArgs e) => _main.SetAutosave(Autosave.IsChecked == true);

    private void CheckForUpdates_Click(object sender, RoutedEventArgs e) =>
        _main.SetCheckForUpdatesAtStart(CheckForUpdates.IsChecked == true);

    private void ShowTipsAtStart_Click(object sender, RoutedEventArgs e) =>
        _main.SetShowTipsAtStart(ShowTipsAtStart.IsChecked == true);

    private void TeleportAfterExport_Click(object sender, RoutedEventArgs e) =>
        _main.SetTeleportAfterExport(TeleportAfterExport.IsChecked == true);

    private void ShowPlayerOnConnect_Click(object sender, RoutedEventArgs e) =>
        _main.SetShowPlayerOnConnect(ShowPlayerOnConnect.IsChecked == true);

    private void EditorToFrontOnShow_Click(object sender, RoutedEventArgs e) =>
        _main.SetEditorToFrontOnShow(EditorToFrontOnShow.IsChecked == true);

    private void SaveBackupsToKeep_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SaveBackupsToKeep.SelectedItem is int keep) _main.SetSaveBackupsToKeep(keep);
    }

    /// <summary>The wheel over the closed list would lower the number, and so the backups that stay, by accident.</summary>
    private void SaveBackupsToKeep_PreviewMouseWheel(object sender, MouseWheelEventArgs e) =>
        e.Handled = !SaveBackupsToKeep.IsDropDownOpen;

    private void ProtectPlayerInFlight_Click(object sender, RoutedEventArgs e) =>
        _main.SetProtectPlayerInFlight(ProtectPlayerInFlight.IsChecked == true);
}
