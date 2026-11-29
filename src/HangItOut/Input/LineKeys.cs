using HangItOut.Native;

namespace HangItOut.Input;

internal enum LineKey { Space, Delete, Escape, Copy, Undo }

/// Keys the line borrows only while the pointer is on it: Space for a
/// preview and Delete to let go over a photo, Ctrl+C, Delete and Escape for
/// a selection, Ctrl+Z to put back. The line never takes the keyboard focus
/// from the app you work in, so these are registered as hot keys for just
/// that moment, and every other app keeps them the rest of the time.
internal sealed class LineKeys : IDisposable
{
    private const int FirstId = 100;
    private const uint ModControl = 0x0002, ModNoRepeat = 0x4000;

    private readonly nint _hwnd;
    private readonly HashSet<LineKey> _held = [];

    public event Action<LineKey>? Pressed;

    public LineKeys()
    {
        var window = MessageWindow.Shared;
        _hwnd = window.Handle;
        window.Add((msg, wParam, _) =>
        {
            if (msg != Win32.WM_HOTKEY || wParam < FirstId || wParam >= FirstId + 5) return null;
            Pressed?.Invoke((LineKey)(wParam - FirstId));
            return 0;
        });
    }

    /// Holds exactly these keys, letting go of the rest.
    public void Hold(IReadOnlySet<LineKey> keys)
    {
        foreach (var key in _held.Except(keys).ToList())
        {
            Win32.UnregisterHotKey(_hwnd, FirstId + (int)key);
            _held.Remove(key);
        }
        foreach (var key in keys.Except(_held).ToList())
        {
            var (mods, vk) = key switch
            {
                LineKey.Space => (0u, 0x20u),
                LineKey.Delete => (0u, 0x2Eu),
                LineKey.Escape => (0u, 0x1Bu),
                LineKey.Copy => (ModControl, (uint)'C'),
                _ => (ModControl, (uint)'Z'),
            };
            // Another app may own the key; then it simply stays theirs.
            if (Win32.RegisterHotKey(_hwnd, FirstId + (int)key, mods | ModNoRepeat, vk)) _held.Add(key);
        }
    }

    public void Dispose() => Hold(new HashSet<LineKey>());
}
