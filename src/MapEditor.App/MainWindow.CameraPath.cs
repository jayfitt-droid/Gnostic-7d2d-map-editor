using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MapEditor.Core.GameLink;
using MapEditor.Core.Messages;

namespace MapEditor.App;

public partial class MainWindow
{
    private GameLinkStatus? _cameraPathGameStatus;

    private void UpdateCameraPathPlay()
    {
        if (_cameraPathTools is null) return;
        _cameraPathTools.PlayReason = _gameLinkActionRunning ? "A Game Link request is in progress."
            : _vm.IsBusy ? "Wait for the current editor operation to finish."
            : _cameraPathGameStatus is { } status && !GameLinkClient.SupportsFlight(status.ModVersion)
                ? CameraPathInstallMessage()
            : _vm.GameLinkIndicator.State != GameLinkIndicatorState.ThisWorld || _cameraPathGameStatus is null ||
                !GameLinkWorld.Matches(GameLinkExportFolder, _cameraPathGameStatus.World)
                ? "Open this exported world in the game and wait for the Game Link plug to turn green."
            : !_vm.GameLinkPlayerReady ? "The player must be in the world and alive."
            : _cameraPathTools.HasPress ? "Finish editing the path."
            : _cameraPathTools.Flight is { TooLong: true } ? "Shorten the camera path."
            : _cameraPathTools.Flight is not { Points.Count: >= 2 } ? "Add at least two distinct points."
            : null;
    }

    private string CameraPathInstallMessage() =>
        $"Install {GameLinkInstallation.PackageName(_install?.MajorVersion ?? 3)} to fly a camera path.";

    private void CameraPathPicker_DropDownClosed(object sender, EventArgs e) => Map.Focus();

    // Picking the path that is already selected doesn't change SelectedItem, so these two show it on the map.
    // For any other path, the controller's SelectedChoice does that.
    private void CameraPathPicker_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement((ComboBox)sender, (DependencyObject)e.OriginalSource) is ComboBoxItem { IsSelected: true })
            _cameraPathTools.ShowOnMap();
    }

    private void CameraPathPicker_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var picker = (ComboBox)sender;
        if (e.Key == Key.Enter && picker.IsDropDownOpen &&
            picker.ItemContainerGenerator.ContainerFromIndex(picker.SelectedIndex) is ComboBoxItem { IsHighlighted: true })
            _cameraPathTools.ShowOnMap();
    }

    private void NewCameraPath_Click(object sender, RoutedEventArgs e)
    {
        _cameraPathTools.AddPath();
        Map.Focus();
    }

    private void RenameCameraPath_Click(object sender, RoutedEventArgs e)
    {
        if (!_cameraPathTools.CanEdit) return;
        var paths = _projectSettings.CameraPaths;
        var path = paths.Current;
        var dialog = new GroupNameDialog("Rename Camera Path", "Rename", path.Name, _ => Task.CompletedTask, _vm.IsModernTheme,
            name => paths.NameError(name, path)) { Owner = this };
        // The controller does nothing if the path is not in the open project any more.
        if (dialog.ShowDialog() == true) _cameraPathTools.RenamePath(path, dialog.GroupName);
        Map.Focus();
    }

    private void DeleteCameraPath_Click(object sender, RoutedEventArgs e)
    {
        if (!_cameraPathTools.CanDeletePath) return;
        var path = _projectSettings.CameraPaths.Current;
        if (path.Points.Count == 0 || ThemedMessageBox.Show(this, new("Delete this camera path?", "", path.Name, " leaves the project.")
            {
                Box = "Undo does not bring it back.",
            },
            "Delete Camera Path", MessageBoxButton.OKCancel, MessageBoxImage.Warning, ["Delete", "Cancel"],
            defaultResult: MessageBoxResult.Cancel, dismissResult: MessageBoxResult.Cancel) == MessageBoxResult.OK)
            _cameraPathTools.DeletePath(path);
        Map.Focus();
    }

    private void ClearCameraPath_Click(object sender, RoutedEventArgs e)
    {
        _cameraPathTools.Clear();
        Map.Focus();
    }

    private async void PlayCameraPath_Click(object sender, RoutedEventArgs e)
    {
        if (_world is not { } world || !_cameraPathTools.CanPlay ||
            _cameraPathTools.Flight is not { Points.Count: >= 2, TooLong: false } flight) return;
        string? folder = GameLinkExportFolder;
        int speed = _cameraPathTools.Speed;
        bool CanSend() => CanUseGameLink(world) && _vm.IsWorldMode && _vm.IsCameraPathTool &&
            string.Equals(folder, GameLinkExportFolder, StringComparison.OrdinalIgnoreCase) &&
            ReferenceEquals(flight, _cameraPathTools.Flight);
        // The button turns off while it works, so the keys go back to the map.
        Map.Focus();

        await RunCheckedGameLinkActionAsync(folder, CanSend, "Play in game", "", "Camera flight cancelled.",
            async (status, _) =>
            {
                if (!GameLinkClient.SupportsFlight(status.ModVersion))
                {
                    _vm.Report(CameraPathInstallMessage(), MessageKind.Error);
                    return;
                }

                bool protect = _settings.ProtectPlayerInFlight;
                try
                {
                    var reply = await _gameLink.FlyAsync(status, speed, flight, protect);
                    if (!reply.Ok)
                    {
                        if (reply.Error is GameLinkError.Unavailable or GameLinkError.NoReply ||
                            GameLinkWorld.IsModMismatch(reply.Error))
                            ShowGameLinkStatus(null, reply.Error);
                        _vm.Report(reply.Message ?? GameLinkErrorText(reply.Error), MessageKind.Error);
                        return;
                    }
                    string started = "Flying the camera path in the game. Press Esc in the game to stop." +
                        GameLinkClient.FlightProtectionNote(protect, status.ModVersion, _install?.MajorVersion ?? 3) +
                        (ExportHasChanges switch
                        {
                            true => " The editor has changes since export: the camera height follows the editor's ground.",
                            null => " The export may be older than this project.",
                            false => "",
                        });
                    if (protect && !GameLinkClient.SupportsBackupAndProtection(status.ModVersion))
                        _vm.Report(started, MessageKind.Warning);
                    else
                        _vm.Status = started;
                    GameWindow.TryActivate();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    _vm.Report($"Could not send the camera path to the game. {ex.Message}", MessageKind.Error);
                }
            }, requireMatch: true);
    }
}
