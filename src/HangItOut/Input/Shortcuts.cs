using System.Text;
using HangItOut.Model;
using HangItOut.Native;

namespace HangItOut.Input;

internal enum Shortcut { Toggle = 1, Search = 2 }

/// The two global shortcuts: show or hide the line (Ctrl+Alt+T) and search
/// it (Ctrl+Alt+F). Either can be changed or removed from the tray menu.
internal sealed class Shortcuts : IDisposable
{
    public const uint Alt = 0x0001, Control = 0x0002, ShiftKey = 0x0004, Win = 0x0008;
    private const uint NoRepeat = 0x4000;

    private readonly nint _hwnd;

    public event Action<Shortcut>? Pressed;

    public Shortcuts()
    {
        var window = MessageWindow.Shared;
        _hwnd = window.Handle;
        window.Add((msg, wParam, _) =>
        {
            if (msg != Win32.WM_HOTKEY || wParam is not (1 or 2)) return null;
            Pressed?.Invoke((Shortcut)wParam);
            return 0;
        });
        Register();
    }

    public static (uint Mods, uint Key) Get(Shortcut which)
    {
        var s = Settings.Current;
        return which == Shortcut.Toggle ? ((uint)s.ToggleMods, (uint)s.ToggleKey) : ((uint)s.SearchMods, (uint)s.SearchKey);
    }

    public void Set(Shortcut which, uint mods, uint key)
    {
        var s = Settings.Current;
        if (which == Shortcut.Toggle) { s.ToggleMods = (int)mods; s.ToggleKey = (int)key; }
        else { s.SearchMods = (int)mods; s.SearchKey = (int)key; }
        Settings.Save();
        Register();
    }

    /// While a new shortcut is being typed, the old ones step aside.
    public void Suspend()
    {
        Win32.UnregisterHotKey(_hwnd, 1);
        Win32.UnregisterHotKey(_hwnd, 2);
    }

    public void Register()
    {
        Suspend();
        foreach (var which in new[] { Shortcut.Toggle, Shortcut.Search })
        {
            var (mods, key) = Get(which);
            if (key != 0 && !Win32.RegisterHotKey(_hwnd, (int)which, mods | NoRepeat, key))
                Log.Write($"Shortcut {Describe(mods, key)} is taken by another app");
        }
    }

    /// "Ctrl+Alt+T", or "None".
    public static string Describe(uint mods, uint key)
    {
        if (key == 0) return Loc.T("None");
        var sb = new StringBuilder();
        if ((mods & Control) != 0) sb.Append("Ctrl+");
        if ((mods & Alt) != 0) sb.Append("Alt+");
        if ((mods & ShiftKey) != 0) sb.Append("Shift+");
        if ((mods & Win) != 0) sb.Append("Win+");
        sb.Append(KeyName(key));
        return sb.ToString();
    }

    private static string KeyName(uint key) => key switch
    {
        >= 'A' and <= 'Z' or >= '0' and <= '9' => ((char)key).ToString(),
        >= 0x70 and <= 0x87 => $"F{key - 0x6F}",
        0x20 => Loc.T("Space"),
        _ => KeyText(key),
    };

    private static unsafe string KeyText(uint key)
    {
        var scan = Win32.MapVirtualKey(key, 0) << 16;
        var buffer = stackalloc char[32];
        var n = Win32.GetKeyNameText((int)scan, buffer, 32);
        return n > 0 ? new string(buffer, 0, n) : $"#{key}";
    }

    public void Dispose() => Suspend();
}
