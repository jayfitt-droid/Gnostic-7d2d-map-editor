using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using MapEditor.App.Editing;
using MapEditor.Core.GameData;
using MapEditor.Core.GameLink;
using MapEditor.Core.Model;

namespace MapEditor.App;

public partial class MainWindow
{
    private long _nextShowPoll;
    private bool _showUnsupported;

    /// <summary>
    /// A request that the editor took from the game but could not show yet. The mod removes a request when it replies,
    /// so the editor keeps it until the user finishes a drag or a busy task, or opens another world (#217).
    /// </summary>
    private (World World, string? Folder, GameLinkPin Request)? _pendingShow;

    private async Task PollShowRequestAsync(World? world, string? folder, GameLinkStatus? status, CancellationToken cancel)
    {
        ShowPendingRequest();
        if (status is null)
        {
            _showUnsupported = false;
            return;
        }
        if (_pendingShow is not null || _showUnsupported || world is null || Environment.TickCount64 < _nextShowPoll ||
            Map.IsMouseCaptured || _prefabTools.IsDragging || GameLinkWorld.ExportName(folder) is not { } name)
            return;

        bool SameWorld() => !cancel.IsCancellationRequested && ReferenceEquals(world, _world) && folder == GameLinkExportFolder;
        if (!CanPollGameLink || !SameWorld()) return;

        _nextShowPoll = Environment.TickCount64 + 2000;
        var reply = await _gameLink.TakeShowRequestAsync(GameLinkPins.WorldKey(name), cancel);
        if (!SameWorld()) return;
        if (reply.Error == GameLinkError.BadRequest) _showUnsupported = true;
        if (reply.Show is not { } request || !GameLinkWorld.Matches(folder, request.World)) return;

        _pendingShow = (world, folder, request);
        ShowPendingRequest();
    }

    private void ShowPendingRequest()
    {
        if (_pendingShow is not { } pending) return;
        var (world, folder, request) = pending;
        if (!ReferenceEquals(world, _world) || folder != GameLinkExportFolder)
        {
            _pendingShow = null;
            return;
        }
        if (_vm.IsBusy || _gameLinkActionRunning || Map.IsMouseCaptured || _prefabTools.IsDragging) return;
        _pendingShow = null;

        if (GamePositionMapPoint(request.X, request.Z, world.Size) is not { } point)
        {
            _vm.Status = "The place you asked to show is outside the editor map.";
            return;
        }

        // Like the player marker's own centring, this view change keeps Follow on.
        _centeringOnPlayer = true;
        try { CenterOnGamePosition(point); }
        finally { _centeringOnPlayer = false; }

        if (!_vm.IsLandMode &&
            GameLinkWorld.PoiAt(world, (int)Math.Floor(request.X), (int)Math.Floor(request.Z), _vm.Prefabs, includeGroupParts: true) is { } prefab)
        {
            if (!_vm.IsPrefabTool && !_vm.IsSelectTool) _vm.SelectedTool = EditorTool.Select;
            _prefabTools.SelectPlaced(prefab);
            _vm.Status = $"Showing your place in the game: {(prefab.Group?.Name ?? GameNames.Current.Poi(prefab.Name))}.";
        }
        else
        {
            _vm.Status = "Showing your place in the game.";
        }

        if (!_settings.EditorToFrontOnShow || !EditorForeground.TryBringToFront(this)) FlashShowRequest();
    }

    /// <summary>Flashes the taskbar button when no editor window is active, without taking the focus.</summary>
    private void FlashShowRequest()
    {
        nint window = new WindowInteropHelper(this).Handle;
        if (window == 0 || Application.Current.Windows.OfType<Window>().Any(w => w.IsActive)) return;

        const uint FLASHW_ALL = 3;
        const uint FLASHW_TIMERNOFG = 12;
        var info = new FlashWindowInfo
        {
            Size = (uint)Marshal.SizeOf<FlashWindowInfo>(),
            Window = window,
            Flags = FLASHW_ALL | FLASHW_TIMERNOFG
        };
        FlashWindowEx(ref info);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashWindowInfo
    {
        public uint Size;
        public nint Window;
        public uint Flags;
        public uint Count;
        public uint Timeout;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FlashWindowEx(ref FlashWindowInfo info);
}
