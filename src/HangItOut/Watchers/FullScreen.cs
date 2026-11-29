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

    private static Win32.POINT Center(nint window)
    {
        Win32.GetWindowRect(window, out var r);
        return new Win32.POINT { X = (r.Left + r.Right) / 2, Y = (r.Top + r.Bottom) / 2 };
    }
}
