using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using CommunityToolkit.Mvvm.ComponentModel;
using MapEditor.Core.IO;

namespace MapEditor.App;

public partial class MainWindow
{
    private void InitializeStartScreen()
    {
        _settings.RecentFilesChanged += async (_, _) =>
        {
            if (StartPanel.IsVisible) await RefreshStartRecentsAsync();
        };
        StartPanel.IsVisibleChanged += async (_, _) =>
        {
            if (StartPanel.IsVisible) await RefreshStartRecentsAsync();
        };
    }

    private async Task RefreshStartRecentsAsync()
    {
        var rows = _settings.RecentFiles.Select((path, index) => new StartRecentRow(RecentWorld.FromPath(path), index > 0)).ToArray();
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

    private sealed class StartRecentRow(RecentWorld entry, bool showDivider) : ObservableObject
    {
        private RecentWorld _entry = entry;
        public bool ShowDivider { get; } = showDivider;
        public RecentWorld Entry
        {
            get => _entry;
            set => SetProperty(ref _entry, value);
        }
    }
}
