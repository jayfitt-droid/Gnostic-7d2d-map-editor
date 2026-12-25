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

    /// <summary>
    /// Opens a resizable window inside its monitor's work area. After that the user can size and move it freely.
    /// </summary>
    public static void FitOnOpen(Window window)
    {
        window.SourceInitialized += (_, _) => FitSize(window.Owner ?? window);
        window.Loaded += (_, _) =>
        {
            if (FitSize(window) is not { } area) return;
            var dpi = VisualTreeHelper.GetDpi(window);
            var corner = window.PointToScreen(new Point());
            double left = Math.Clamp(corner.X, area.Left, Math.Max(area.Left, area.Right - window.Width * dpi.DpiScaleX));
            double top = Math.Clamp(corner.Y, area.Top, Math.Max(area.Top, area.Bottom - window.Height * dpi.DpiScaleY));
            if (Math.Abs(left - corner.X) >= 1) window.Left += (left - corner.X) / dpi.DpiScaleX;
            if (Math.Abs(top - corner.Y) >= 1) window.Top += (top - corner.Y) / dpi.DpiScaleY;
        };

        MonitorRect? FitSize(Window onMonitor)
        {
            if (WorkAreaOf(onMonitor) is not { } area) return null;
            var dpi = VisualTreeHelper.GetDpi(onMonitor);
            window.Width = Math.Min(window.Width, (area.Right - area.Left) / dpi.DpiScaleX);
            window.Height = Math.Min(window.Height, (area.Bottom - area.Top) / dpi.DpiScaleY);
            return area;
        }
    }

    private static MonitorRect? WorkAreaOf(Window window)
    {
        nint handle = new WindowInteropHelper(window).Handle;
        if (handle == 0) return null;
        nint monitor = MonitorFromWindow(handle, 2); // MONITOR_DEFAULTTONEAREST
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetMonitorInfo(monitor, ref info) ? info.WorkArea : null;
    }

    private void LimitToMonitor(Window window)
    {
        if (WorkAreaOf(window) is not { } area) return;
        _workArea = area;
        _dialog.MaxHeight = (area.Bottom - area.Top) / VisualTreeHelper.GetDpi(_dialog).DpiScaleY;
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
