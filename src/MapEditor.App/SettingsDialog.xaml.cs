using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using MapEditor.Core.GameData;
using MapEditor.Core.Theming;

namespace MapEditor.App;

public partial class SettingsDialog : Window
{
    private readonly MainWindow _main;
    private bool _refreshingGameFolders;
    private bool _changingGameFolders;
    private bool _closingGameFolders;
    private bool _changingPrefabSources;

    internal SettingsDialog(MainWindow main, string theme, ColourMode colours, bool autosave, bool checkForUpdates)
    {
        _main = main;
        InitializeComponent();
        Owner = main;
        ThemeFlat.IsChecked = theme == AppSettings.FlatTheme;
        ThemeModern.IsChecked = theme == AppSettings.ModernTheme;
        ColourSystem.IsChecked = colours == ColourMode.System;
        ColourLight.IsChecked = colours == ColourMode.Light;
        ColourDark.IsChecked = colours == ColourMode.Dark;
        Autosave.IsChecked = autosave;
        CheckForUpdates.IsChecked = checkForUpdates;
        RefreshGameFolders();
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
            GameFolders.IsEnabled = !_changingGameFolders && folders.Count > 0;
            BrowseGameFolder.IsEnabled = !_changingGameFolders;
            ChangeUserDataFolder.IsEnabled = !_changingGameFolders && userData is not null;
            RefreshPrefabSources();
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
        if (_refreshingGameFolders || _changingGameFolders || _closingGameFolders || GameFolders.IsDropDownOpen) return;
        RefreshGameFolders();
    }

    /// <summary>Enter commits the highlighted folder only after the list has closed, so the choice is read later.</summary>
    private void GameFolders_DropDownClosed(object sender, EventArgs e)
    {
        _closingGameFolders = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, async () =>
        {
            _closingGameFolders = false;
            if (!IsVisible || _refreshingGameFolders || _changingGameFolders ||
                GameFolders.SelectedItem is not RecentGameFolder { IsCurrent: false } folder) return;
            await ChangeFoldersAsync(() => _main.SelectRecentGameFolderAsync(folder.Path));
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

    private async Task ChangeFoldersAsync(Func<Task> change)
    {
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
        PrefabCounts.Text = _main.HasLoadedPrefabGameFolder
            ? $"Prefabs that are absent from the base game: {mods:N0} from Mods, {local:N0} from LocalPrefabs."
            : "";
    }

    private async void PrefabSources_Click(object sender, RoutedEventArgs e)
    {
        var enabled = PrefabSources.Game;
        if (UseModPrefabs.IsChecked == true) enabled |= PrefabSources.Mods;
        if (UseLocalPrefabs.IsChecked == true) enabled |= PrefabSources.Local;
        _changingPrefabSources = true;
        UseModPrefabs.IsEnabled = UseLocalPrefabs.IsEnabled = false;
        try
        {
            await _main.SetPrefabSourcesAsync(enabled);
        }
        finally
        {
            _changingPrefabSources = false;
            if (IsVisible) RefreshPrefabSources();
        }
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
}
