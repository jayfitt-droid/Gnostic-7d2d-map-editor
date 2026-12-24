using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace MapEditor.App;

/// <summary>
/// Keeps a dialog that sizes itself to its content inside its monitor's work area: it limits the height, and moves
/// the dialog up when it grows past the bottom.
/// </summary>
internal sealed class DialogMonitorFit
{
    private readonly Window _dialog;
    private MonitorRect? _workArea;

    private DialogMonitorFit(Window dialog) => _dialog = dialog;

    public static void Attach(Window dialog)
    {
        var fit = new DialogMonitorFit(dialog);
        dialog.SourceInitialized += (_, _) => fit.LimitToMonitor(dialog.Owner ?? dialog);
        dialog.Loaded += (_, _) =>
        {
            fit.LimitToMonitor(dialog);
            fit.MoveInside();
        };
        dialog.LocationChanged += (_, _) =>
        {
            if (dialog.IsLoaded) fit.LimitToMonitor(dialog);
        };
        dialog.DpiChanged += (_, _) =>
        {
            fit.LimitToMonitor(dialog);
            dialog.Dispatcher.InvokeAsync(fit.MoveInside, DispatcherPriority.Loaded);
        };
        dialog.SizeChanged += (_, e) =>
        {
            if (dialog.IsLoaded && e.HeightChanged)
                dialog.Dispatcher.InvokeAsync(fit.MoveInside, DispatcherPriority.Loaded);
        };
    }

    private void LimitToMonitor(Window window)
    {
        nint handle = new WindowInteropHelper(window).Handle;
        if (handle == 0) return;
        nint monitor = MonitorFromWindow(handle, 2); // MONITOR_DEFAULTTONEAREST
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info)) return;
        _workArea = info.WorkArea;
        _dialog.MaxHeight = (info.WorkArea.Bottom - info.WorkArea.Top) / VisualTreeHelper.GetDpi(_dialog).DpiScaleY;
    }

    private void MoveInside()
    {
        if (!_dialog.IsVisible || _workArea is not { } area) return;
        double top = _dialog.PointToScreen(new Point()).Y;
        double scale = VisualTreeHelper.GetDpi(_dialog).DpiScaleY;
        double height = Math.Min(_dialog.ActualHeight, _dialog.MaxHeight) * scale;
        double fittedTop = Math.Clamp(top, area.Top, Math.Max(area.Top, area.Bottom - height));
        if (Math.Abs(fittedTop - top) >= 1) _dialog.Top += (fittedTop - top) / scale;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public MonitorRect MonitorArea, WorkArea;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint window, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
}
