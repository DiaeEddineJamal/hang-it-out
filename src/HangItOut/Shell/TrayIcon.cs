using System.Runtime.InteropServices;
using HangItOut.Native;

namespace HangItOut.Shell;

/// The notification area icon and the global shortcut. A temporary, plain
/// menu for now: the full Fluent settings menu comes with Milestone 4.
internal sealed unsafe class TrayIcon : IDisposable
{
    private const string ClassName = "HangItOut.Tray";
    private const uint CallbackMessage = Win32.WM_APP + 1;
    private const int ToggleHotKey = 1;
    private const uint NIN_SELECT = 0x0400;
    private const uint NIN_KEYSELECT = 0x0401;

    private const uint MenuShow = 1;
    private const uint MenuQuit = 2;

    private static TrayIcon? s_current;

    private readonly nint _hwnd;
    private readonly uint _taskbarCreated;

    public event Action? ToggleRequested;
    public event Action? QuitRequested;
    public Func<bool> IsLineShown { get; set; } = () => false;

    public TrayIcon()
    {
        s_current = this;

        // Follow the system's dark mode in the menu.
        try { Win32.SetPreferredAppMode(1); Win32.FlushMenuThemes(); } catch { }

        var instance = Win32.GetModuleHandle(null);
        fixed (char* name = ClassName)
        {
            var wc = new Win32.WNDCLASSEXW
            {
                cbSize = sizeof(Win32.WNDCLASSEXW),
                lpfnWndProc = (nint)(delegate* unmanaged<nint, uint, nint, nint, nint>)&WndProc,
                hInstance = instance,
                lpszClassName = name,
            };
            Win32.RegisterClassEx(wc);
        }
        // A hidden top-level window: message-only windows miss the
        // TaskbarCreated broadcast that lets the icon survive Explorer restarts.
        _hwnd = Win32.CreateWindowEx(0, ClassName, "Hang It Out", 0, 0, 0, 0, 0, 0, 0, instance, 0);
        _taskbarCreated = Win32.RegisterWindowMessage("TaskbarCreated");
        AddIcon();

        // Ctrl+Alt+T shows or hides the line, as on the original.
        Win32.RegisterHotKey(_hwnd, ToggleHotKey, 0x0002 | 0x0001 | 0x4000 /* Ctrl | Alt | NoRepeat */, 'T');
    }

    private Win32.NOTIFYICONDATAW Data()
    {
        var d = new Win32.NOTIFYICONDATAW
        {
            cbSize = sizeof(Win32.NOTIFYICONDATAW),
            hWnd = _hwnd,
            uID = 1,
            uFlags = 0x1 | 0x2 | 0x4 | 0x80, // NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP
            uCallbackMessage = CallbackMessage,
            hIcon = Win32.LoadIcon(0, 32512 /* IDI_APPLICATION */),
            uVersion = 4,
        };
        "Hang It Out".AsSpan().CopyTo(new Span<char>(d.szTip, 128));
        return d;
    }

    private void AddIcon()
    {
        var d = Data();
        Win32.Shell_NotifyIcon(0 /* NIM_ADD */, d);
        Win32.Shell_NotifyIcon(4 /* NIM_SETVERSION */, d);
    }

    private void ShowMenu(int x, int y)
    {
        var menu = Win32.CreatePopupMenu();
        Win32.AppendMenu(menu, 0, MenuShow, IsLineShown() ? "Hide line\tCtrl+Alt+T" : "Show line\tCtrl+Alt+T");
        Win32.AppendMenu(menu, 0x800 /* MF_SEPARATOR */, 0, null);
        Win32.AppendMenu(menu, 0, MenuQuit, "Quit Hang It Out");

        Win32.SetForegroundWindow(_hwnd);
        var command = (uint)Win32.TrackPopupMenuEx(menu, 0x100 | 0x2 /* TPM_RETURNCMD | TPM_RIGHTBUTTON */, x, y, _hwnd, 0);
        Win32.PostMessage(_hwnd, Win32.WM_NULL, 0, 0);
        Win32.DestroyMenu(menu);

        if (command == MenuShow) ToggleRequested?.Invoke();
        else if (command == MenuQuit) QuitRequested?.Invoke();
    }

    [UnmanagedCallersOnly]
    private static nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        try
        {
            if (s_current is { } self && hwnd == self._hwnd)
            {
                if (msg == CallbackMessage)
                {
                    var ev = (uint)(lParam & 0xFFFF);
                    if (ev == Win32.WM_CONTEXTMENU)
                        self.ShowMenu((short)(wParam & 0xFFFF), (short)((wParam >> 16) & 0xFFFF));
                    else if (ev is NIN_SELECT or NIN_KEYSELECT)
                        self.ToggleRequested?.Invoke();
                    return 0;
                }
                if (msg == Win32.WM_HOTKEY && wParam == ToggleHotKey)
                {
                    self.ToggleRequested?.Invoke();
                    return 0;
                }
                if (msg == self._taskbarCreated)
                {
                    self.AddIcon();
                    return 0;
                }
            }
        }
        catch
        {
            // Exceptions must not cross back into Windows.
        }
        return Win32.DefWindowProc(hwnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        var d = Data();
        Win32.Shell_NotifyIcon(2 /* NIM_DELETE */, d);
        Win32.UnregisterHotKey(_hwnd, ToggleHotKey);
        Win32.DestroyWindow(_hwnd);
        if (s_current == this) s_current = null;
    }
}
