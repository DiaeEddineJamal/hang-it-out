using System.Runtime.InteropServices;
using HangItOut.Native;
using Microsoft.UI.Dispatching;

namespace HangItOut.Input;

/// Follows the pointer without polling: a low-level mouse hook on its own
/// thread does a few comparisons per move and only wakes the UI thread when
/// something changes. That keeps the app at 0% CPU while you work.
internal sealed unsafe class MouseWatcher : IDisposable
{
    /// How long the pointer rests against the top edge before the line comes
    /// down: short enough to feel instant, long enough that a quick trip to
    /// the top of the screen does not trigger it.
    private const int RevealDelayMs = 250;

    private static MouseWatcher? s_current;

    private readonly DispatcherQueue _ui;
    private readonly Thread _thread;
    // The edge timer, on the hook thread; 0 when not running.
    private nuint _dwell;
    private uint _threadId;

    private volatile bool _revealed;
    private volatile bool _forceReport;
    private volatile Zone? _zone;

    // Only touched on the hook thread.
    private bool _inBand;
    private nint _bandMonitor;
    private bool _lastInside, _lastOver;

    private sealed record Zone(Win32.RECT Area, Win32.RECT[] Photos);

    /// The pointer rested in the middle of a monitor's top edge. UI thread.
    public event Action<nint>? EdgeRested;

    /// The pointer entered or left the line's zone or a photo. UI thread.
    public event Action<bool, bool>? PointerMoved;

    /// The pointer moved within the line's zone while it is down, in screen
    /// pixels. UI thread; only the latest position when moves come quickly.
    public event Action<Win32.POINT>? PointerAt;
    private long _latest;
    private int _pending;

    public bool RevealFromEdge { get; set; } = true;

    public bool Revealed
    {
        get => _revealed;
        set
        {
            _revealed = value;
            _forceReport = value;
        }
    }

    public MouseWatcher(DispatcherQueue ui)
    {
        _ui = ui;
        s_current = this;
        _thread = new Thread(Run) { IsBackground = true, Name = "Hang It Out mouse" };
        _thread.Start();
    }

    public void SetZone(Win32.RECT area, Win32.RECT[] photos)
    {
        _zone = new Zone(area, photos);
        _forceReport = true;
    }

    public bool PointerInZone()
    {
        Win32.GetCursorPos(out var p);
        return _zone?.Area.Contains(p) == true;
    }

    private void Run()
    {
        _threadId = Win32.GetCurrentThreadId();
        var hook = Win32.SetWindowsHookEx(14 /* WH_MOUSE_LL */,
            (nint)(delegate* unmanaged<int, nint, nint, nint>)&HookProc,
            Win32.GetModuleHandle(null), 0);
        while (Win32.GetMessage(out var msg, 0, 0, 0) > 0)
        {
            if (msg.message == Win32.WM_TIMER && msg.hwnd == 0 && (nuint)msg.wParam == _dwell)
            {
                Disarm();
                DwellElapsed();
                continue;
            }
            Win32.TranslateMessage(msg);
            Win32.DispatchMessage(msg);
        }
        if (hook != 0) Win32.UnhookWindowsHookEx(hook);
    }

    [UnmanagedCallersOnly]
    private static nint HookProc(int code, nint wParam, nint lParam)
    {
        if (code >= 0 && (uint)wParam == Win32.WM_MOUSEMOVE && s_current is { } self)
        {
            try { self.OnMove(((Win32.MSLLHOOKSTRUCT*)lParam)->pt); }
            catch { /* never let an exception reach the hook chain */ }
        }
        return Win32.CallNextHookEx(0, code, wParam, lParam);
    }

    private void OnMove(Win32.POINT p)
    {
        if (_revealed)
        {
            _inBand = false;
            if (_zone is not { } zone) return;
            var inside = zone.Area.Contains(p);
            var over = false;
            if (inside)
            {
                foreach (var r in zone.Photos)
                {
                    if (r.Contains(p)) { over = true; break; }
                }
            }
            if (inside != _lastInside || over != _lastOver || _forceReport)
            {
                _forceReport = false;
                _lastInside = inside;
                _lastOver = over;
                _ui.TryEnqueue(() => PointerMoved?.Invoke(inside, over));
            }
            // Where the pointer is, for the photos to feel it brush past.
            // Moves are merged: the UI thread hears about the latest one only,
            // at most once per turn of its loop.
            if (inside && PointerAt is not null)
            {
                Volatile.Write(ref _latest, ((long)p.X << 32) | (uint)p.Y);
                if (Interlocked.Exchange(ref _pending, 1) == 0)
                {
                    _ui.TryEnqueue(() =>
                    {
                        Volatile.Write(ref _pending, 0);
                        var packed = Volatile.Read(ref _latest);
                        PointerAt?.Invoke(new Win32.POINT { X = (int)(packed >> 32), Y = (int)packed });
                    });
                }
            }
            return;
        }

        if (!RevealFromEdge) return;
        var inBand = InRevealBand(p, out var monitor);
        if (inBand && (!_inBand || monitor != _bandMonitor))
        {
            _inBand = true;
            _bandMonitor = monitor;
            Disarm();
            _dwell = Win32.SetTimer(0, 0, RevealDelayMs, 0);
        }
        else if (!inBand && _inBand)
        {
            _inBand = false;
            Disarm();
        }
    }

    /// The rest at the edge is timed on this thread's own message loop: a
    /// thread-pool timer can be late by most of a second when the pool is
    /// busy, and the line would come down sluggishly.
    private void Disarm()
    {
        if (_dwell == 0) return;
        Win32.KillTimer(0, _dwell);
        _dwell = 0;
    }

    /// The middle third of a monitor's top edge brings the line down, so
    /// the tabs and buttons near the corners stay easy to reach.
    private static bool InRevealBand(Win32.POINT p, out nint monitor)
    {
        monitor = Win32.MonitorFromPoint(p, Win32.MONITOR_DEFAULTTONEAREST);
        var m = Win32.MonitorInfo(monitor).rcMonitor;
        if (p.Y > m.Top + 1) return false;
        var third = m.Width / 3;
        return p.X >= m.Left + third && p.X < m.Right - third;
    }

    private void DwellElapsed()
    {
        Win32.GetCursorPos(out var p);
        // Dragging a window to the top for Snap layouts is not resting there.
        if (_revealed || Win32.AnyMouseButtonDown() || !InRevealBand(p, out var monitor)) return;
        _ui.TryEnqueue(() => EdgeRested?.Invoke(monitor));
    }

    public void Dispose()
    {
        if (_threadId != 0) Win32.PostThreadMessage(_threadId, Win32.WM_QUIT, 0, 0);
        if (s_current == this) s_current = null;
    }
}
