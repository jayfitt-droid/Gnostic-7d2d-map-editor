using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace MapEditor.App;

/// <summary>Brings the editor in front of the game (#696).</summary>
internal static class EditorForeground
{
    private const int Restore = 9;

    /// <summary>Returns false if the editor is still behind another program.</summary>
    public static bool TryBringToFront(Window main)
    {
        if (IsForeground()) return true;
        nint window = new WindowInteropHelper(main).Handle;
        if (window == 0) return false;
        // SW_RESTORE brings a maximised window back maximised.
        if (IsIconic(window)) ShowWindow(window, Restore);
        // A modal dialog disables its owner, so the dialog takes the focus.
        if (!IsWindowEnabled(window)) window = GetLastActivePopup(window);
        // Windows refuses SetForegroundWindow from a background process. An empty mouse input makes this process
        // the last input source, without a key press or a change to system settings.
        var input = new Input();
        SendInput(1, ref input, Marshal.SizeOf<Input>());
        SetForegroundWindow(window);
        // SetForegroundWindow can report success when Windows only flashed the taskbar button.
        return IsForeground();
    }

    private static bool IsForeground()
    {
        nint window = GetForegroundWindow();
        return window != 0 && GetWindowThreadProcessId(window, out uint processId) != 0 && processId == Environment.ProcessId;
    }

    // Type 0 is mouse input, the largest member of the native union, so the other members are not needed.
    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public MouseInput Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X;
        public int Y;
        public uint Data;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }

    [DllImport("user32.dll")]
    private static extern uint SendInput(uint count, ref Input input, int size);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowEnabled(nint window);

    [DllImport("user32.dll")]
    private static extern nint GetLastActivePopup(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint window, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint window);
}
