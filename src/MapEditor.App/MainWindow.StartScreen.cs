using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;

namespace MapEditor.App;

public partial class MainWindow
{
    public static readonly RoutedUICommand QuickWorldCommand = new("Make world", nameof(QuickWorldCommand), typeof(MainWindow));

    private void InitializeStartScreen()
    {
        var sizes = NewWorldPreferences.Sizes.ToList();
        QuickWorldSize.ItemsSource = sizes.Select(NewWorldDialog.SizeLabel).ToList();
        QuickWorldSize.SelectedIndex = sizes.IndexOf(new NewWorldPreferences().Size);
        RefreshQuickWorldPresets();

        _settings.RecentFilesChanged += async (_, _) =>
        {
            if (StartPanel.IsVisible) await RefreshStartRecentsAsync();
        };
        StartPanel.IsVisibleChanged += async (_, _) =>
        {
            if (!StartPanel.IsVisible) return;
            RefreshQuickWorldPresets();
            await RefreshStartRecentsAsync();
        };
    }

    private void RefreshQuickWorldPresets()
    {
        var selectedName = (QuickWorldPreset.SelectedItem as GeneratorPreset)?.Name;
        var presets = BuiltInPresets.All.Concat(_settings.GeneratorPresets).ToList();
        QuickWorldPreset.ItemsSource = presets;
        QuickWorldPreset.SelectedItem = NewWorldPreferences.FindPreset(selectedName, presets);
    }

    private async void QuickWorld_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (QuickWorldSize.SelectedIndex >= 0 && QuickWorldPreset.SelectedItem is GeneratorPreset preset)
            await _documentController.QuickWorldAsync(NewWorldPreferences.Sizes[QuickWorldSize.SelectedIndex], preset);
    }

    private async Task RefreshStartRecentsAsync()
    {
        var paths = RecentList.Display(_settings.RecentFiles, _settings.PinnedFiles, AppSettings.MaxRecentFiles);
        var rows = paths.Select((path, index) => new StartRecentRow(RecentWorld.FromPath(path), index > 0, _settings.IsPinned(path))).ToArray();
        StartRecentList.ItemsSource = rows;
        EmptyStartRecents.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        await Task.WhenAll(rows.Select(async row =>
        {
            row.Entry = await Task.Run(row.Entry.ReadMetadata);
        }));
    }

    private async void DrawNewWorld_Click(object sender, RoutedEventArgs e)
    {
        if (_documentController.Activity.CanOpen) await _documentController.DrawNewWorldAsync();
    }

    private void StartTours_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button) return;
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void ToggleRecentPin_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string path }) return;
        if (_settings.IsPinned(path)) _settings.UnpinRecent(path);
        else _settings.PinRecent(path);
        _settings.Save();
    }

    private sealed class StartRecentRow(RecentWorld entry, bool showDivider, bool isPinned) : ObservableObject
    {
        private RecentWorld _entry = entry;
        public bool ShowDivider { get; } = showDivider;
        public bool IsPinned { get; } = isPinned;
        public string PinMenuHeader => IsPinned ? "_Unpin from Recent" : "_Pin to Recent";
        public RecentWorld Entry
        {
            get => _entry;
            set => SetProperty(ref _entry, value);
        }
    }
}
