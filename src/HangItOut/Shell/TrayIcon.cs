using HangItOut.Native;

namespace HangItOut.Shell;

/// One item of the tray menu. Children make it a submenu; null is a separator.
internal sealed record MenuEntry(string Text, Action? Action = null, bool Checked = false, bool Enabled = true,
                                 IReadOnlyList<MenuEntry?>? Children = null);

/// The notification area icon and the global shortcut. The menu is a plain
/// Windows menu for now, in the system's light or dark theme; the Fluent
/// menu comes with Milestone 4.
internal sealed unsafe class TrayIcon : IDisposable
{
    private const uint CallbackMessage = Win32.WM_APP + 1;
    private const int ToggleHotKey = 1;
    private const uint NIN_SELECT = 0x0400;
    private const uint NIN_KEYSELECT = 0x0401;

    private readonly nint _hwnd;
    private readonly uint _taskbarCreated;

    public event Action? ToggleRequested;

    /// Asked for each time the menu opens, so it always shows current state.
    public Func<IReadOnlyList<MenuEntry?>> Menu { get; set; } = () => [];

    public TrayIcon()
    {
        // Follow the system's dark mode in the menu.
        try { Win32.SetPreferredAppMode(1); Win32.FlushMenuThemes(); } catch { }

        var window = MessageWindow.Shared;
        _hwnd = window.Handle;
        _taskbarCreated = Win32.RegisterWindowMessage("TaskbarCreated");
        window.Add(OnMessage);
        AddIcon();

        // Ctrl+Alt+T shows or hides the line, as on the original.
        Win32.RegisterHotKey(_hwnd, ToggleHotKey, 0x0002 | 0x0001 | 0x4000 /* Ctrl | Alt | NoRepeat */, 'T');
    }

    private nint? OnMessage(uint msg, nint wParam, nint lParam)
    {
        if (msg == CallbackMessage)
        {
            var ev = (uint)(lParam & 0xFFFF);
            if (ev == Win32.WM_CONTEXTMENU)
                ShowMenu((short)(wParam & 0xFFFF), (short)((wParam >> 16) & 0xFFFF));
            else if (ev is NIN_SELECT or NIN_KEYSELECT)
                ToggleRequested?.Invoke();
            return 0;
        }
        if (msg == Win32.WM_HOTKEY && wParam == ToggleHotKey)
        {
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
        var actions = new List<Action>();
        var menu = Build(Menu(), actions);

        Win32.SetForegroundWindow(_hwnd);
        var command = Win32.TrackPopupMenuEx(menu, 0x100 | 0x2 /* TPM_RETURNCMD | TPM_RIGHTBUTTON */, x, y, _hwnd, 0);
        Win32.PostMessage(_hwnd, Win32.WM_NULL, 0, 0);
        Win32.DestroyMenu(menu); // submenus go with it

        if (command > 0 && command <= actions.Count) actions[command - 1]();
    }

    private static nint Build(IReadOnlyList<MenuEntry?> entries, List<Action> actions)
    {
        const uint MF_GRAYED = 0x1, MF_CHECKED = 0x8, MF_POPUP = 0x10, MF_SEPARATOR = 0x800;
        var menu = Win32.CreatePopupMenu();
        foreach (var entry in entries)
        {
            if (entry is null)
            {
                Win32.AppendMenu(menu, MF_SEPARATOR, 0, null);
                continue;
            }
            var flags = (entry.Checked ? MF_CHECKED : 0) | (entry.Enabled ? 0 : MF_GRAYED);
            if (entry.Children is { } children)
            {
                Win32.AppendMenu(menu, flags | MF_POPUP, (nuint)Build(children, actions), entry.Text);
                continue;
            }
            nuint id = 0;
            if (entry.Action is { } action)
            {
                actions.Add(action);
                id = (nuint)actions.Count;
            }
            Win32.AppendMenu(menu, flags, id, entry.Text);
        }
        return menu;
    }

    public void Dispose()
    {
        var d = Data();
        Win32.Shell_NotifyIcon(2 /* NIM_DELETE */, d);
        Win32.UnregisterHotKey(_hwnd, ToggleHotKey);
    }
}
