using HangItOut.Native;

namespace HangItOut.Watchers;

/// Knows when to stay hidden: a game, a video or a presentation filling a
/// monitor should not get a clothesline across the top. Animating over a
/// full-screen game is also far more expensive, as the compositor keeps
/// pace with the game.
internal static class FullScreen
{
    /// Whether the line also comes down over full-screen apps, so captures
    /// stay within reach while you work in one. Off unless turned on.
    public static bool ShowLineOver { get; set; }

    /// True when the line should keep away from the given monitor.
    public static bool BlocksLine(nint monitor) => !ShowLineOver && IsActive(monitor);

    /// True when the app in front fills the whole of the given monitor,
    /// taskbar included, without being a maximised window.
    public static bool IsActive(nint monitor)
    {
        var window = Win32.GetForegroundWindow();
        if (window == 0 || window == Win32.GetShellWindow() || Win32.IsZoomed(window)) return false;

        // The desktop and the taskbar are not apps.
        var cls = Win32.ClassOf(window);
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return false;

        if (Win32.MonitorFromPoint(Center(window), Win32.MONITOR_DEFAULTTONEAREST) != monitor) return false;
        if (!Win32.GetWindowRect(window, out var r)) return false;
        var m = Win32.MonitorInfo(monitor).rcMonitor;
        return r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom;
    }

    private const uint Notification = Win32.WM_APP + 7;
    private static bool s_watching;

    /// Windows tells the taskbar, and any app registered the same way,
    /// whenever a full-screen app opens or closes: no polling needed. The
    /// registration reserves no screen space.
    public static void Watch(Action<bool> changed)
    {
        if (s_watching) return;
        var window = MessageWindow.Shared;
        var data = new Win32.APPBARDATA
        {
            cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Win32.APPBARDATA>(),
            hWnd = window.Handle,
            uCallbackMessage = Notification,
        };
        if (Win32.SHAppBarMessage(Win32.ABM_NEW, ref data) == 0) return;
        s_watching = true;
        window.Add((msg, wParam, lParam) =>
        {
            if (msg != Notification) return null;
            if ((uint)wParam == Win32.ABN_FULLSCREENAPP) changed(lParam != 0);
            return 0;
        });
    }

    public static void StopWatching()
    {
        if (!s_watching) return;
        var data = new Win32.APPBARDATA
        {
            cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Win32.APPBARDATA>(),
            hWnd = MessageWindow.Shared.Handle,
        };
        Win32.SHAppBarMessage(Win32.ABM_REMOVE, ref data);
        s_watching = false;
    }

    private static Win32.POINT Center(nint window)
    {
        Win32.GetWindowRect(window, out var r);
        return new Win32.POINT { X = (r.Left + r.Right) / 2, Y = (r.Top + r.Bottom) / 2 };
    }
}
