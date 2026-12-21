using System.IO;
using System.Windows;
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
