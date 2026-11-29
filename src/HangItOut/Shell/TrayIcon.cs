using HangItOut.Native;

namespace HangItOut.Shell;

/// One item of the tray menu. Children make it a submenu; null is a
/// separator. Checkable items show a check mark when Checked.
internal sealed record MenuEntry(string Text, Action? Action = null, bool Checked = false, bool Enabled = true,
                                 IReadOnlyList<MenuEntry?>? Children = null, string? Glyph = null, bool Checkable = false);

/// The notification area icon. A click shows or hides the line; a right
/// click opens the menu.
internal sealed unsafe class TrayIcon : IDisposable
{
    private const uint CallbackMessage = Win32.WM_APP + 1;
    private const uint NIN_SELECT = 0x0400;
    private const uint NIN_KEYSELECT = 0x0401;

    private readonly nint _hwnd;
    private readonly uint _taskbarCreated;
    private readonly nint _icon;

    public event Action? ToggleRequested;
    /// A right click, at this point on screen.
    public event Action<int, int>? MenuRequested;

    public TrayIcon(nint icon)
    {
        var window = MessageWindow.Shared;
        _hwnd = window.Handle;
        _icon = icon != 0 ? icon : Win32.LoadIcon(0, 32512 /* IDI_APPLICATION */);
        _taskbarCreated = Win32.RegisterWindowMessage("TaskbarCreated");
        window.Add(OnMessage);
        AddIcon();
    }

    private nint? OnMessage(uint msg, nint wParam, nint lParam)
    {
        if (msg == CallbackMessage)
        {
            var ev = (uint)(lParam & 0xFFFF);
            if (ev == Win32.WM_CONTEXTMENU)
                MenuRequested?.Invoke((short)(wParam & 0xFFFF), (short)((wParam >> 16) & 0xFFFF));
            else if (ev is NIN_SELECT or NIN_KEYSELECT)
                ToggleRequested?.Invoke();
            return 0;
        }
        if (msg == _taskbarCreated)
        {
            AddIcon();
            return 0;
        }
        return null;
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
            hIcon = _icon,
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

    public void Dispose()
    {
        var d = Data();
        Win32.Shell_NotifyIcon(2 /* NIM_DELETE */, d);
    }
}
