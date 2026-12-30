using System.Drawing;
using System.Runtime.InteropServices;
using ZZZScannerNext.Interop;

namespace ZZZScannerNext.Scanning;

// This describes the top-level window, not the cloud render child's size
// or the game's graphics presentation mode. Only the category leaves here.
internal static class GameWindowMode
{
    private const uint Child = 0x40000000;
    private const uint Minimized = 0x20000000;
    private const uint Visible = 0x10000000;
    private const uint Maximized = 0x01000000;
    private const uint Frame = 0x00C00000 | 0x00040000; // WS_CAPTION | WS_THICKFRAME

    internal static string Classify(uint style, Rectangle window, Rectangle screen, Rectangle work)
    {
        if ((style & (Visible | Child | Minimized)) != Visible ||
            window.Width <= 0 || window.Height <= 0 || screen.Width <= 0 || screen.Height <= 0 ||
            work.Width <= 0 || work.Height <= 0 || !screen.Contains(work) || !screen.IntersectsWith(window))
            return "unknown";
        // Native maximization can include invisible resize margins around
        // the work area. Reject a transient style/geometry disagreement.
        if ((style & Maximized) != 0) return window.Contains(work) ? "maximized" : "unknown";
        if ((style & Frame) != 0) return "windowed";
        // An ordinary taskbar-sized popup and a shifted or spanning window
        // do not cover just this monitor. No exclusive mode is inferred.
        return window == screen ? "borderless_fullscreen" : "borderless_windowed";
    }

    internal static string Read(GameWindowTarget target)
    {
        if (!GameWindowDiscovery.IsCurrent(target)) return "unknown";
        var root = target.Handle;
        var monitor = MonitorFromWindow(root, 0); // MONITOR_DEFAULTTONULL
        var bounds = new MonitorBounds { Size = (uint)Marshal.SizeOf<MonitorBounds>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfoW(monitor, ref bounds) ||
            NativeMethods.TryGetWindowRect(root) is not { } rectangle) return "unknown";
        var style = GetWindowLongW(root, -16); // GWL_STYLE is a DWORD on both architectures.
        return GameWindowDiscovery.IsCurrent(target)
            ? Classify(style, rectangle, bounds.Screen, bounds.Work)
            : "unknown";
    }

    // MONITORINFO deliberately excludes the device name in MONITORINFOEX.
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorBounds
    {
        public uint Size;
        public NativeRect Screen;
        public NativeRect Work;
        public uint Flags;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowLongW(IntPtr handle, int index);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr MonitorFromWindow(IntPtr handle, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorBounds bounds);
}
